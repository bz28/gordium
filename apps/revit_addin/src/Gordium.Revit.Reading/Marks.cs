namespace Gordium.Revit.Reading;

// The architect's marks (docs/revit/revit_interior_reading_design.md, section 3; Ben, 2026-11-19, decision 1):
// Gordium's shared parameters, added to a project by the add-in on first use (MarkSetup). Written here as data, so
// the Revit layer only copies them into Revit, and the tests read the same list.

/// <summary>What a mark holds (the Revit layer maps each to its <c>SpecTypeId</c>: <c>Boolean.YesNo</c>,
/// <c>String.Text</c>, <c>Length</c>, <c>Int.Integer</c>, <c>Area</c>; a length held in feet, an area in square feet,
/// Revit's internal units).</summary>
public enum MarkValueKind { YesNo, Text, Length, Integer, Area }

/// <summary>Whether a mark is set on each element (<c>InstanceBinding</c>) or once on its type (<c>TypeBinding</c>).</summary>
public enum MarkBinding { Instance, Type }

/// <summary>One Gordium shared parameter.</summary>
/// <param name="Name">Its name in Revit, as the design note writes it.</param>
/// <param name="Guid">Its shared-parameter GUID. <b>Never changed</b>: the GUID is what makes it the same parameter in
/// every project, schedule and tag; a new GUID would be a different parameter and every mark set on the old one
/// would read as not set. The reader reads a mark by its GUID only, never by name, so a firm's own parameter of
/// the same name is never read as Gordium's.</param>
/// <param name="Kind">What it holds.</param>
/// <param name="Binding">On each element, or once on its type.</param>
/// <param name="Categories">The categories it is bound to, by built-in name.</param>
/// <param name="Feeds">The interior description's field it feeds (for the architect's tooltip and the tests).</param>
/// <param name="Description">The tooltip Revit shows the architect.</param>
public sealed record MarkDefinition(string Name, Guid Guid, MarkValueKind Kind, MarkBinding Binding,
                                    IReadOnlyList<string> Categories, string Feeds, string Description);

/// <summary>Gordium's marks, exactly the design note's section 3 table.</summary>
public static class Marks
{
    public const string Rooms = "OST_Rooms";
    public const string Windows = "OST_Windows";
    public const string Doors = "OST_Doors";
    public const string Railings = "OST_StairsRailing";
    public const string ProjectInformation = "OST_ProjectInformation";
    public const string Levels = "OST_Levels";

    /// <summary>The group the parameters are written under in the shared-parameter file Gordium makes.</summary>
    public const string Group = "Gordium";

    public static readonly MarkDefinition SleepingRoom = new(
        "Gordium: Sleeping room", new("938333c3-b268-495a-8835-5c667a514122"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Rooms], "rooms[].sleeping",
        "Yes for a room used or meant for sleeping (a bedroom). Every room needs Yes or No: one left blank and no room is read for egress.");

    public static readonly MarkDefinition EscapeOpening = new(
        "Gordium: Escape opening", new("04893afb-a562-4d71-b5c9-28c4e9541060"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Windows, Doors], "openings[].escape",
        "Yes for the window or door that is its room's emergency escape and rescue opening. Every window and door needs Yes or No, except one between two rooms (never an escape opening): one other left blank and no opening is read for egress.");

    public static readonly MarkDefinition ExitDoor = new(
        "Gordium: Exit door", new("ba0a9f39-5bce-4e05-98f9-15b639b9eb2a"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Doors], "doors[].exit",
        "Yes for the dwelling's required exit door. Every door needs Yes or No, except one between two rooms (never the exit door): one other left blank and no door is read for egress.");

    public static readonly MarkDefinition Operation = new(
        "Gordium: Operation", new("7b1e6d97-1774-458d-8f46-90002a1881c0"), MarkValueKind.Text, MarkBinding.Type,
        [Windows, Doors], "openings[].operation, doors[].operation",
        "How this type opens, one of: " + string.Join(", ", Operations.Words) + ".");

    public static readonly MarkDefinition ClearWidth = new(
        "Gordium: Clear width", new("8cb5d70c-116d-4621-9876-fd15c4c55f5c"), MarkValueKind.Length, MarkBinding.Type,
        [Windows, Doors], "openings[].stated_clear.width, doors[].stated_clear.width",
        "A length, in this project's length units (Manage > Project Units: 3 typed is 3 ft in a feet project, 3 mm in a millimeter one): the maker's net clear opening width, as the maker publishes it for egress. For a door, measured as R318.2 " +
        "measures it: between the face of the door open 90 degrees and the stop (never the door's size or its rough opening).");

    public static readonly MarkDefinition ClearHeight = new(
        "Gordium: Clear height", new("8a8a2307-84a5-4a36-9121-c21453707702"), MarkValueKind.Length, MarkBinding.Type,
        [Windows, Doors], "openings[].stated_clear.height, doors[].stated_clear.height",
        "A length, in this project's length units (Manage > Project Units: 3 typed is 3 ft in a feet project, 3 mm in a millimeter one): the maker's net clear opening height, as the maker publishes it for egress. For a door, measured as R318.2 " +
        "measures it: from the top of the threshold to the bottom of the stop.");

    public static readonly MarkDefinition ClearOffset = new(
        "Gordium: Clear offset", new("07f4d517-54a6-4e39-ba85-90c299137a28"), MarkValueKind.Length, MarkBinding.Type,
        [Windows], "openings[].stated_clear.bottom",
        "A length, in this project's length units (Manage > Project Units: 3 typed is 3 ft in a feet project, 3 mm in a millimeter one): the height of the clear opening's bottom above the window's sill line (where Sill Height places it). Blank is not 0: no clear opening is sent.");

    public static readonly MarkDefinition ClearSource = new(
        "Gordium: Clear source", new("2bc7eaef-1770-4077-870b-450ed224adde"), MarkValueKind.Text, MarkBinding.Type,
        [Windows, Doors], "openings[].stated_clear.source, doors[].stated_clear.source",
        "The maker's publication the clear opening came from (catalogue, product line, hardware option).");

    /// <summary>How many leaves a door type's opening has (<c>doors[].leaves</c>, BCNYS 1010.1.1): 1, or 2 for a pair
    /// with no mullion between them, set once on the type (Type Properties), like its clear opening. Blank, or another
    /// number: not sent, so the door width rule needs review for every door of the type (never a pass).</summary>
    public static readonly MarkDefinition DoorLeaves = new(
        "Gordium: Leaves", new("f23ad40b-e048-4b61-a92a-b7963e64d4cf"), MarkValueKind.Integer, MarkBinding.Type,
        [Doors], "doors[].leaves",
        "A count: how many leaves this door type's opening has: 1 for a single leaf; 2 for a pair with no mullion between them. A pair with a mullion is two door openings, each needing the 32 in itself: give 1 only if this type's Gordium: Clear width is the narrower leaf's own opening, else 2. " +
        "BCNYS 1010.1.1: \"Where this section requires a minimum clear opening width of 32 inches (813 mm) and a door opening includes two door leaves without a mullion, one leaf shall provide a minimum clear opening width of 32 inches (813 mm).\" " +
        "1: the door's clear width is checked against 32 in. 2: one leaf of the pair must give the 32 in, which the maker's clear opening of the whole pair doesn't show, so a person checks. Blank or any other number: the door width needs review.");

    /// <summary>What latches or locks a door (<c>doors[].hardware</c>, BCNYS 1010.2.8), one of <see cref="HardwareWords"/>,
    /// set on each door: no Revit door family or type parameter says it (Revit has no built-in hardware parameter, and a
    /// firm's own "Hardware Set" names a set in its specification, not what the set holds). Blank or a word not in the
    /// list: not sent, so the panic hardware rule needs review for the door (never a pass).</summary>
    public static readonly MarkDefinition DoorHardware = new(
        "Gordium: Hardware", new("9900f8fa-52dd-4654-bda2-1e1a4b9cb959"), MarkValueKind.Text, MarkBinding.Instance,
        [Doors], "doors[].hardware",
        "What latches or locks this door, one of: " + HardwareWords.Table.Listed + ". Panic or fire exit hardware: its only latch or lock is panic hardware or fire exit hardware. " +
        "With an electric lock: that, and an electric lock the hardware releases (1010.2.8 exception 2 allows it only in Groups A and E). Other latch or lock: any other (a lever latch, a deadbolt, a thumb turn). No latch or lock: none at all. " +
        "BCNYS 1010.2.8: \"Swinging doors serving a Group H occupancy and swinging doors serving rooms or spaces with an occupant load of 50 or more in a Group A or E occupancy shall not be provided with a latch or lock other than panic hardware or fire exit hardware.\" " +
        "Blank: the panic hardware rule needs review for a swinging door in a building that may be Group H, A or E.");

    /// <summary>Whether the Toposolids (and older topography surfaces) in the design checked show the finished ground
    /// (<c>openings[].ground_outside</c>, GroundReader): the code measures from the finished ground (RCNYS R202 GRADE,
    /// "The finished ground level adjoining the building at all exterior walls"), and a Toposolid may be the survey's
    /// existing ground, which nothing in Revit tells apart (Rhino's picked terrain isn't taken as finished either). On
    /// Project Information, as <see cref="GroundFrom"/> is. Yes: the ground at each window is read from them, and at each door
    /// whose type's clear height is confirmed (GroundReader, InteriorReader.DoorBottom). Blank: it is where the phases show it (GroundReader.PhasesShow), else not;
    /// No: it isn't (the Gordium: Below grade and Well marks, or a review; one the phases contradict is noted).</summary>
    public static readonly MarkDefinition ToposolidFinished = new(
        "Gordium: Toposolid is finished ground", new("bbb69f1e-d644-4830-8ba0-cd958c04bbb8"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "openings[].ground_outside",
        "Yes when the Toposolids (or older topography surfaces) in this design show the finished ground, as it will be built after any regrading, not the existing ground of a survey. " +
        "RCNYS R202: \"GRADE. The finished ground level adjoining the building at all exterior walls.\" " +
        "Yes: Gordium reads the ground just outside each window from them (a door's only where its type's clear height is confirmed, its clear bottom then bounded), so whether an escape window is below grade, and how deep its area well is at least, are measured (a Gordium: Below grade or Well depth mark set on the opening wins, and one that disagrees with the ground needs review). " +
        "Blank: read where the project's phases show it (its existing ground drawn in an earlier phase and demolished in a later one, under the ground at the window, and every Toposolid of the design made in the last phase anything is built in), else not read. " +
        "No: not read (where the phases point to it being the finished ground, Read inside notes that the two disagree). Not read, the Gordium: Below grade and Well marks are what the area well rules use, and blank ones need review.");

    // ---- an escape opening's place below the ground and its area well (BCNYS 1031.5; RCNYS R319.4 for a house): set on
    // each window or door, sent as openings[].stated_well. A well isn't in Revit's vocabulary (firms draw it as a generic
    // model, an in-place family or a maker's family, each its own way, or not at all), so its size, ladder and what
    // reaches into it can't be read from the model for certain. Below grade and the depth are measured from the ground
    // where a Toposolid shows the finished ground (ToposolidFinished, GroundReader); a mark set wins, and one the ground
    // contradicts needs review. Each is read only on an opening marked Gordium: Escape opening; blank is not stated,
    // never 0 or No, and its rule needs review.

    private const string Projected = " (Manage > Project Units: 3 typed is 3 ft in a feet project, 3 mm in a millimeter one): ";

    public static readonly MarkDefinition BelowGrade = new(
        "Gordium: Below grade", new("250e27a5-d58b-4ddf-8ece-b35235ccc1f2"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.below_grade",
        "Yes when the bottom of this escape opening's clear opening is below the ground outside it (the adjacent grade). " +
        "BCNYS 1031.5: \"An emergency escape and rescue opening with the bottom of the clear opening below the adjacent grade shall be provided with an area well in accordance with Sections 1031.5.1 through 1031.5.3.\" " +
        "Yes: its area well is checked from its Gordium: Well marks. No: it needs no area well. Blank: read from the Toposolid where Gordium: Toposolid is finished ground is Yes, or blank and the phases show the finished ground (see that mark; for a door, only with its type's clear height confirmed), else the area well rules need review. Set, it wins over the Toposolid; the two disagreeing needs review.");

    public static readonly MarkDefinition WellArea = new(
        "Gordium: Well area", new("6e368439-8dd1-48c8-99bf-eff9afd45b39"), MarkValueKind.Area, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.area",
        AreaWords + " (Manage > Project Units: 9 typed is 9 sq ft in a square-feet project, 9 m² in a square-meters one): the horizontal area inside this escape opening's area well, as built (a curved well's own area, never its width times its projection; at least 9 sq ft, BCNYS 1031.5.1). " +
        "Blank: the well's area needs review. It is checked with Gordium: Well other encroachment and Gordium: Well ladder encroachment: anything else in the well's required dimensions, or a ladder or steps reaching in more than the law allows, fails it; a ladder or steps the open window blocks, reaching in 6 in or less in a well over 44 in deep, needs review.");

    public static readonly MarkDefinition WellWidth = new(
        "Gordium: Well width", new("6305ccee-e00f-4870-868f-e58241f9a0ef"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.width",
        LengthWords + Projected + "the inside width of this escape opening's area well, measured along the wall (at least 36 in, BCNYS 1031.5.1). Blank: the well's width needs review. It is checked with Gordium: Well other encroachment and Gordium: Well ladder encroachment: anything else in the well's required dimensions, or a ladder or steps reaching in more than the law allows, fails it; a ladder or steps the open window blocks, reaching in 6 in or less in a well over 44 in deep, needs review.");

    public static readonly MarkDefinition WellProjection = new(
        "Gordium: Well projection", new("8814e090-d06c-467c-ae0f-c0518835997f"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.projection",
        LengthWords + Projected + "how far the inside of this escape opening's area well projects out from the wall (at least 36 in, BCNYS 1031.5.1). Blank: the well's projection needs review. It is checked with Gordium: Well other encroachment and Gordium: Well ladder encroachment: anything else in the well's required dimensions, or a ladder or steps reaching in more than the law allows, fails it; a ladder or steps the open window blocks, reaching in 6 in or less in a well over 44 in deep, needs review.");

    public static readonly MarkDefinition WellDepth = new(
        "Gordium: Well depth", new("8aba2fba-b56c-4825-ab0f-86247ec221c8"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.depth",
        LengthWords + Projected + "the vertical depth of this escape opening's area well, from the ground around it down to the well's floor. " +
        "BCNYS 1031.5.2: \"Area wells with a vertical depth of more than 44 inches (1118 mm) shall be equipped with an approved permanently affixed ladder or steps.\" " +
        "Blank: where Gordium: Toposolid is finished ground is Yes, or blank and the phases show the finished ground (a door with its type's clear height confirmed), the ground over the opening's bottom is the least the well can be deep (its floor isn't drawn), used only past 44 in and as a reading to confirm; else whether it needs a ladder or steps needs review. Set less than that least depth: review.");

    public static readonly MarkDefinition WellLadder = new(
        "Gordium: Well ladder or steps", new("a9a70071-4f69-40e0-9db5-a713f65b7e6a"), MarkValueKind.Text, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.ladder",
        "What this escape opening's area well has, permanently affixed, to climb out by, one of: " + WellLadderWords.Listed + ". Blocked when open: the window or door, fully open, obstructs it. " +
        "BCNYS 1031.5.2: \"The ladder or steps shall not be obstructed by the emergency escape and rescue opening when the window or door is in the open position.\" " +
        "None: nothing reaches into the well's dimensions from a ladder or steps. Blank: the ladder rules need review.");

    public static readonly MarkDefinition WellLadderWidth = new(
        "Gordium: Well ladder width", new("2cfc1b61-245d-4783-afab-6eefd4fae35a"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.ladder_width",
        LengthWords + Projected + "the least inside width of the area well's ladder (between its rails) or steps (at least 12 in, BCNYS 1031.5.2.1 and 1031.5.2.2). Blank: the ladder's or steps' width needs review.");

    public static readonly MarkDefinition WellRungProjection = new(
        "Gordium: Well rung projection", new("18694498-b560-4e59-95ac-a555e05d71ec"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.ladder_projection",
        LengthWords + Projected + "the least distance the area well ladder's rungs stand out from the wall they are fixed to (at least 3 in, BCNYS 1031.5.2.1). Blank: the ladder's projection needs review.");

    public static readonly MarkDefinition WellRungSpacing = new(
        "Gordium: Well rung spacing", new("a380f476-72bc-4ee8-9720-296d49313a30"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.rung_spacing",
        LengthWords + Projected + "the greatest vertical spacing of the area well ladder's rungs, center to center. " +
        "BCNYS 1031.5.2.1: \"Ladders or rungs shall have an inside width of at least 12 inches (305 mm), shall project at least 3 inches (76 mm) from the wall and shall be spaced not more than 18 inches (457 mm) on center (o.c.) vertically for the full height of the area well.\" Blank: the rung spacing needs review.");

    public static readonly MarkDefinition WellStepTread = new(
        "Gordium: Well step tread", new("8b6628e2-2ee7-434e-ad15-b563fa95ccca"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.step_tread",
        LengthWords + Projected + "the least tread depth of the area well's steps. " +
        "BCNYS 1031.5.2.2: \"Steps shall have an inside width of not less than 12 inches (305 mm), shall have treads greater than 5 inches (127 mm) in depth and a riser height not greater than 18 inches (457 mm) for the full height of the area well.\" Blank: the steps' treads need review.");

    public static readonly MarkDefinition WellStepRiser = new(
        "Gordium: Well step riser", new("444f0f5a-3046-4ce6-91b7-570b5cf3e23c"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.step_riser",
        LengthWords + Projected + "the greatest riser height of the area well's steps, the top and bottom steps included (at most 18 in, BCNYS 1031.5.2.2). Blank: the steps' risers need review.");

    public static readonly MarkDefinition WellLadderFullHeight = new(
        "Gordium: Well ladder full height", new("f982cb20-0562-4a16-9cd8-40f8642b9ddb"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.full_height",
        "Yes when the area well's ladder or steps run its full height, from its floor to the top (BCNYS 1031.5.2.1 and 1031.5.2.2: for the full height of the area well). No: they stop short. Blank: the ladder rules need review.");

    public static readonly MarkDefinition WellLadderEncroachment = new(
        "Gordium: Well ladder encroachment", new("f9c44848-4643-4aca-a1c2-e073d03694d8"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.ladder_encroachment",
        LengthWords + Projected + "how far the area well's ladder or steps (blocked or not) reach into the well's required dimensions (the 36 in by 36 in clear zone); 0 where they reach into none. " +
        "BCNYS 1031.5.1 exception: \"The ladder or steps required by Section 1031.5.2 shall be permitted to encroach not more than 6 inches (152 mm) into the required dimensions of the area well.\" (RCNYS R319.4.1 has the same words.) " +
        "Only a ladder or steps a well over 44 in deep requires, clear of the open window, may reach in, 6 in at most; any other reach fails the well's size (one the open window blocks, within 6 in, needs review). " +
        "Blank, with a ladder or steps: the well's size rules need review (with Gordium: Well ladder or steps None, it is 0).");

    public static readonly MarkDefinition WellOtherEncroachment = new(
        "Gordium: Well other encroachment", new("961cebf6-451f-4b59-8151-f10eedcf1db5"), MarkValueKind.Length, MarkBinding.Instance,
        [Windows, Doors], "openings[].stated_well.other_encroachment",
        LengthWords + Projected + "how far anything in the area well other than its ladder or steps (a meter, a downspout, a bracket) reaches into the well's required dimensions (the 36 in by 36 in clear zone); 0 where nothing does. " +
        "No exception allows it (BCNYS 1031.5.1, RCNYS R319.4.1): anything over 0 fails the well's size. Blank: the well's size rules need review.");

    /// <summary>The area well marks, in the order the reader sends them, each with the <c>stated_well</c> key it fills.</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string Key)> WellMarks { get; } =
    [
        (BelowGrade, "below_grade"), (WellArea, "area"), (WellWidth, "width"), (WellProjection, "projection"), (WellDepth, "depth"),
        (WellLadder, "ladder"), (WellLadderWidth, "ladder_width"), (WellRungProjection, "ladder_projection"),
        (WellRungSpacing, "rung_spacing"), (WellStepTread, "step_tread"), (WellStepRiser, "step_riser"),
        (WellLadderFullHeight, "full_height"), (WellLadderEncroachment, "ladder_encroachment"),
        (WellOtherEncroachment, "other_encroachment"),
    ];

    /// <summary>A corridor's walls' fire-resistance rating, in minutes (<c>rooms[].fire_rating_hours</c>, sent in hours):
    /// the architect's statement of the assemblies (BCNYS Table 1020.2), never read from the walls' geometry.</summary>
    public static readonly MarkDefinition CorridorFireRating = new(
        "Gordium: Corridor rating minutes", new("3e9778e1-4f8d-40cc-a224-58933cb06a45"), MarkValueKind.Integer,
        MarkBinding.Instance, [Rooms], "rooms[].fire_rating_hours",
        "A count: on a room whose Gordium: Use is Corridor, the minutes of fire-resistance rating of its walls (0 where they aren't rated; 30 for 1/2 hour, 60 for 1 hour; the least, where its walls differ), as the wall assemblies are rated. " +
        "BCNYS 1020.2: \"Corridors shall be fire-resistance rated in accordance with Table 1020.2.\" Blank: the corridor rating rules need review.");

    /// <summary>Whether a corridor's walls are smoke partitions (<c>rooms[].walls_smoke_partitions</c>, NFPA 101 2012 8.4).</summary>
    public static readonly MarkDefinition SmokePartitionWalls = new(
        "Gordium: Smoke partition walls", new("6a953c28-38f7-49d7-8e3c-5f38cc3aa78c"), MarkValueKind.YesNo,
        MarkBinding.Instance, [Rooms], "rooms[].walls_smoke_partitions",
        "On a room whose Gordium: Use is Corridor: Yes when its walls form smoke partitions (NFPA 101 2012 8.4, a continuous membrane that restricts smoke). No: they don't. Blank: the rules that turn on it need review.");

    public static readonly MarkDefinition ClearConfirmed = new(
        "Gordium: Clear confirmed", new("66ced3f6-2dd7-4aa7-a0ce-89d086652103"), MarkValueKind.Text, MarkBinding.Type,
        [Windows, Doors], "openings[].stated_clear, doors[].stated_clear (the confirmation stamp)",
        "Written by Gordium when the architect confirms this type's clear opening. Don't type in it: any change leaves the type unconfirmed.");

    public static readonly MarkDefinition TopRailIsHandrail = new(
        "Gordium: Top rail is handrail", new("8f09dc9e-0975-42ba-8a4b-43e43b393578"), MarkValueKind.YesNo, MarkBinding.Type,
        [Railings], "stairs[].handrails",
        "Yes when this railing type's top rail is also the stair's handrail (34 to 38 in up).");

    /// <summary>The project-wide tick that the stairs found are all the house's stairs (design note, sections 2 and 3:
    /// a Yes/No on Project Information; unset is not stated). Without Yes, no stair is read: a stair missed would go
    /// unchecked.</summary>
    public static readonly MarkDefinition AllStairs = new(
        "Gordium: These are all the stairs", new("90205a68-1eaf-4ca2-a350-0cb24012986c"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "stairs (sent only when Yes)",
        "Yes once every stair of the house is drawn as a Revit stair (not a generic model or an in-place family). Blank or No: no stair is read for egress.");

    /// <summary>The project-wide tick that the railings found are all the house's guards and handrails (design note,
    /// sections 2 and 3; step 5): without Yes no guard is read (a guard drawn as a low wall would go unchecked) and no
    /// stair's handrails are (a handrail drawn as a wall sweep would leave the width at the handrail read too wide).</summary>
    public static readonly MarkDefinition AllGuards = new(
        "Gordium: These are all the guards and handrails", new("80055f84-3feb-492a-b581-331ff692a2a9"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "guards and stairs[].handrails (sent only when Yes)",
        "Yes once every guard and handrail of the house is drawn as a Revit railing (not a wall, a wall sweep or a generic model). Blank or No: no guard or handrail is read for egress.");

    // ---- the lot facts "Check my project" sends (reading design note, section 9): on Project Information, typed by
    // the architect (the street edge picked by Gordium). Unset is not stated: a required one unset and nothing is sent.

    /// <summary>The lot's street address, as the architect types it (GOD-6: the Setup form's first input). The form looks
    /// it up (design_checker.lookup_box, site_lookup) and shows what the City's and State's maps say (the zoning district,
    /// the tax parcel, the lot's area); each is only a suggestion until the architect chooses it. Sent to the checker as
    /// the lot fact "address": it decides the place whose codes apply (Ben's adjustment 6, rule_format.place). Kept here
    /// so it isn't asked again. Its words name no example address (GOD-21, Ben
    /// 2026-12-19).</summary>
    public static readonly MarkDefinition Address = new(
        "Gordium: Address", new("df263bab-51d2-4591-89b4-d65d06452ff7"), MarkValueKind.Text, MarkBinding.Instance,
        [ProjectInformation], "",
        "The lot's street address, with its town, state and ZIP code: it decides which codes apply. Gordium's Project details looks it up on the City's and State's maps and shows what they say: the zoning district, the tax parcel and the lot's area, each a suggestion you choose or not.");

    /// <summary>The place a Look up found the lot in, and the address it found it at (SavedPlace), written by Gordium:
    /// the only way a lot is checked under a place's zoning (Ben, 2026-12-08: never from the address's words).</summary>
    public static readonly MarkDefinition Place = new(
        "Gordium: Place", new("cba76746-fde3-413f-8596-8d7dd94fa013"), MarkValueKind.Text, MarkBinding.Instance,
        [ProjectInformation], "facts.jurisdiction",
        "Written by Gordium when Look up, in Gordium's Project details, finds the lot on the City of Ithaca's own parcel map: the City's zoning is then checked. Don't type in it: it holds only for the address it was found at, so an address typed since is looked up again.");

    /// <summary>The code books ticked in Setup's Codes tab, for the place they were ticked at (SavedBooks): blank, every
    /// book Gordium checks there (Linear GOD-7 item 4: the architect chooses which books are checked).</summary>
    public static readonly MarkDefinition CodeBooks = new(
        "Gordium: Code books", new("7b17e3bb-8b73-4f70-b500-b44534851d2a"), MarkValueKind.Text, MarkBinding.Instance,
        [ProjectInformation], "facts.code_books",
        "Written by Gordium when you untick a code book in Gordium's Project details (Code books): only the books ticked are checked, and each one unticked is said not checked. Blank: every code book Gordium checks here. Don't type in it: tick the books in Project details.");

    /// <summary>The zoning district, as the architect confirms it (never an address lookup's suggestion).</summary>
    public static readonly MarkDefinition Zone = new(
        "Gordium: Zone", new("7c0c478b-5959-44fd-bf53-ca89d9302bf0"), MarkValueKind.Text, MarkBinding.Instance,
        [ProjectInformation], "facts.zone",
        "The lot's zoning district exactly as the local zoning map writes it (City of Ithaca: R-1b, R-2a, R-3a...). Typed by you, so confirmed: Gordium never fills it from an address lookup.");

    /// <summary>The use: on Project Information the building's, in the checker's own word (one_family_detached...); on
    /// a Room the room's (escape routes, docs/revit/revit_interior_reading_design.md section 10), one of
    /// <see cref="RoomUses.Words"/>. One parameter for both (the same GUID, bound to both categories): Gordium can't add
    /// a second parameter of the same name (MarkSetup refuses a name another parameter has), and which use it is
    /// follows from the element it is on. A Room with Gordium: Function and no Gordium: Use: the checker reads a use
    /// from the function as Gordium's reading, never as stated (model_measurement/routes/room_use.py). To do: one
    /// choice in Mark for egress for a room's Use and Function together.</summary>
    public static readonly MarkDefinition Use = new(
        "Gordium: Use", new("0a732869-f46a-4fbd-bab9-4d60735d96f3"), MarkValueKind.Text, MarkBinding.Instance,
        [ProjectInformation, Rooms], "facts.use (on Project Information), rooms[].use (on a Room)",
        "On Project Information: what the building is used for, in Gordium's word for the use (one_family_detached, one_family_semi_detached...); a word the district doesn't list needs review, never a pass. " +
        "On a Room: what the room is, one of: " + string.Join(", ", RoomUses.Words) + ". Blank: an escape route never passes through the room.");

    /// <summary>Whether a room can be locked (<c>rooms[].lockable</c>): a route never passes through one that can.
    /// Blank is not stated: the room is end-only.</summary>
    public static readonly MarkDefinition CanBeLocked = new(
        "Gordium: Can be locked", new("5b0d7c3e-2f41-4a8e-9c63-1e7a4f2b9d05"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Rooms], "rooms[].lockable",
        "Yes when the room can be locked against the people passing through it (then no escape route passes through it); No when it can't. Blank: an escape route never passes through the room.");

    /// <summary>Whether the architect states a room is one an exit route may pass through (<c>rooms[].pass_through</c>,
    /// IBC 1014.2 item 1). Blank is not stated: the room is end-only.</summary>
    public static readonly MarkDefinition PassThrough = new(
        "Gordium: Pass through", new("c2e94a61-7d3b-4f5e-8a10-6b9d3e2f4c87"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Rooms], "rooms[].pass_through",
        "Yes when an escape route may pass through this room: it is accessory to the rooms it serves, with a discernible path to an exit (IBC 1014.2 item 1). No when it may not. A corridor needs Yes or No too. Blank: an escape route never passes through the room.");

    /// <summary>Which exit a door is (<c>doors[].exit_kind</c>), in IBC 1016.1's own list, one of
    /// <see cref="ExitKinds.Words"/>. Blank: not an exit (exits are marked, never guessed).</summary>
    public static readonly MarkDefinition Exit = new(
        "Gordium: Exit", new("e7a3c519-04d2-4b86-b1f5-93c8d6a2e470"), MarkValueKind.Text, MarkBinding.Instance,
        [Doors], "doors[].exit_kind, doors[].exit_id",
        "For a door that is an exit of the building, which kind, one of: " + ExitKinds.Listed + ". Every door into one stair enclosure is the same exit. Blank: not an exit (Gordium never guesses one).");

    /// <summary>Whether the architect states nobody occupies a room (<c>rooms[].not_occupied</c>, route note decision 1b):
    /// an abandoned space, a room whose door is permanently fixed shut, a shaft. Yes: NFPA 101's travel and common path
    /// aren't measured from its points (7.6.1(1): "starting from the most remote point subject to occupancy"), each such
    /// figure naming it; the IBC's still are (1016.1: "the most remote point within a story"). Never makes a room
    /// crossable or not. Refused on a sleeping room or a day-care room. Blank or No: occupied, measured.</summary>
    public static readonly MarkDefinition NotOccupied = new(
        "Gordium: Not occupied", new("306bccbe-b2f7-4a73-9169-6be76fb46202"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Rooms], "rooms[].not_occupied",
        "Yes when nobody occupies this space: abandoned, its door permanently fixed shut, a shaft or chase (not a room visited for storage, maintenance, testing or inspection, NFPA 101 A.3.3.21.6). " +
        "Then NFPA 101's travel distance and common path aren't measured from it (7.6.1: from points subject to occupancy), each saying so; the IBC's still are (1016.1). Blank or No: occupied, measured.");

    /// <summary>A room's function as BCNYS Table 1004.5 lists them (<c>rooms[].function</c>), one of
    /// <see cref="RoomFunctions.Words"/>: the Building Code's occupant loads are worked out from it (its factor, gross or
    /// net). Stated by the architect, never guessed: the Setup form may suggest one from the room's name, written only
    /// when the architect accepts it. Blank: not stated, and the room's occupant load (and its story's) needs review; a
    /// word not in the list: sent as typed, which the checker says and reads as needs review, never as no function.</summary>
    public static readonly MarkDefinition RoomFunction = new(
        "Gordium: Function", new("de595662-5386-4cab-9245-600eefb9462d"), MarkValueKind.Text, MarkBinding.Instance,
        [Rooms], "rooms[].function",
        "The room's function as the 2025 Building Code of New York State's Table 1004.5 lists them (its occupant load factor is read from it), " +
        "or Porch, Balcony, Deck or Terrace for a room that is outdoors (its area is then no indoor floor area, and a door into it a door to the outside), " +
        "or Vestibule for a room that is only a way out behind an exit stair (no occupant load of its own; its door out is the stair's), one of: " +
        RoomFunctions.Listed + ". Leave it blank on an exit stair enclosure or exit passageway and on a room whose Gordium: Use is Corridor, Closet or Toilet. " +
        "Blank on any other room, or a word not in the list (sent as typed, and said): the room's occupant load and its story's need review " +
        "(a room named just Porch, Balcony, Deck or Terrace is read as outdoors; one whose name only holds such a word leaves its story's escape routes at review).");

    /// <summary>The dwelling unit a room belongs to (<c>rooms[].unit</c>), the architect's name for it ("1A", "Apt 2"):
    /// where any room of a story has one, the story's dwelling units (BCNYS Table 1006.3.4(1)) are counted from the
    /// marks, one unit per name, instead of grouped from the drawing (model_measurement/routes/dwelling_units.py). Sent
    /// as typed, trimmed; blank is not stated. A mark naming two units, or a name the drawing disagrees with, leaves the
    /// count at needs review (the checker says which).</summary>
    public static readonly MarkDefinition RoomUnit = new(
        "Gordium: Unit", new("631bdd26-d64d-4d89-b192-04321c4bc82e"), MarkValueKind.Text, MarkBinding.Instance,
        [Rooms], "rooms[].unit",
        "The name of the dwelling unit this room belongs to (1A, Apt 2), the same on every room of that unit, its halls, baths and closets included. " +
        "Where any room on a level has one, Gordium counts that story's dwelling units (BCNYS Table 1006.3.4(1)) from these names, one unit per name, instead of working them out from the drawing. " +
        "Leave it blank on a room shared between units (mark that room's Gordium: Use Corridor or Lobby) and on a room of no unit. One name per room: a room with two names, " +
        "a unit's rooms not joined to each other, or a room left blank that may be a unit's, and the count needs review.");

    public static readonly MarkDefinition LotSurveyed = new(
        "Gordium: Lot surveyed", new("133d30e3-832f-4956-88c3-6b48989ac3f7"), MarkValueKind.YesNo, MarkBinding.Instance,
        [ProjectInformation], "facts.lot_surveyed",
        "Yes when the property line is drawn from a survey; No when it is traced from the tax map (its measures then carry the map's 2 ft accuracy). Blank: nothing is checked.");

    public static readonly MarkDefinition CornerLot = new(
        "Gordium: Corner lot", new("b37e1302-284e-4440-bc43-a44309ea8991"), MarkValueKind.YesNo, MarkBinding.Instance,
        [ProjectInformation], "facts.corner_lot",
        "Yes when the lot is on two streets. Blank: the yards need review until you answer.");

    /// <summary>The lot edges along the street, written by Gordium when the architect clicks them (StreetEdges).</summary>
    public static readonly MarkDefinition StreetEdge = new(
        "Gordium: Street edge", new("260b3e70-6b9b-45d2-8137-a5c18db9ccf5"), MarkValueKind.Text, MarkBinding.Instance,
        [ProjectInformation], "facts.street_line",
        "Written by Gordium when you click the lot edge along the street (Pick on plan, in Gordium's Project details). Don't type in it: an edge it can't find on the lot is asked for again.");

    /// <summary>Which of Gordium's spot-grade markers the ground is read from (<c>grade_from</c>).</summary>
    public static readonly MarkDefinition GroundFrom = new(
        "Gordium: Ground from", new("aa4ea7e3-5a41-48da-b6a8-979f3dfb3e5c"), MarkValueKind.Text, MarkBinding.Instance,
        [ProjectInformation], "facts.grade_from",
        "Which of Gordium's spot-grade markers give the ground: " + string.Join(" or ", GroundWords.Select(w => w.Word)) +
        ". Place them from Gordium's Project details (More facts, Lot and site: “Place spot grades” or “Place finished spot grades”), clicking the Toposolid " +
        "around the building: one beyond each corner, at least 6 ft out both ways from the building's outermost edge, " +
        "roof overhangs and balconies included, and one within 2 ft of every wall of every story, measured in plan " +
        "(where an upper story overhangs: outside its walls, and under it beside the walls below). Spot grades are the ground as it is; say whether they are the finished ground with " +
        "“Gordium: Spot grades are finished ground”. Blank: no ground is sent, so building height and stories need review " +
        "(a Toposolid isn't read for zoning yet).");

    /// <summary>Whether the plain spot grades (Ground from: Spot grades) are the finished ground, nothing near the house
    /// regraded (<c>grade_is</c>: Rhino's "No regrading near the house"; GOD-218 PR 2). Yes: finished; No: existing;
    /// blank: not stated (height and stories need review). Not sent with Finished spot grades, which are finished
    /// already (a No there would make them existing ground).</summary>
    public static readonly MarkDefinition SpotGradesFinished = new(
        "Gordium: Spot grades are finished ground", new("ebee472a-ad89-492b-9060-9b2e2d240fc7"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "facts.grade_is",
        "Yes when Gordium's spot grades (Ground from: “Spot grades”) are the finished ground: nothing near the house will be " +
        "regraded. Height is measured from the grade plane (Building Code 202; Ithaca zoning §325-3B where zoning is " +
        "checked): the average of the finished ground at the building's exterior walls; where the ground slopes away " +
        "from a wall, its lowest point between the building and the lot line, or within 6 ft of the building where the " +
        "lot line is more than 6 ft away. Yes: height and stories are measured from them, where the Toposolid under each is read as the " +
        "finished ground (“Gordium: Toposolid is finished ground” Yes, or the phases show it; else the check is refused, " +
        "naming the markers). No: they are the existing ground, and height " +
        "and stories need review until the finished ground is given (“Finished spot grades”). Blank: not stated, and " +
        "height and stories need review. Not read with “Finished spot grades”.");

    /// <summary>The number of stories the architect states for the whole building (<c>facts.stories</c>): optional,
    /// never required, a whole number 1 or more, sent as the architect's statement. The measuring keeps it only within
    /// what the drawing allows (never fewer than the floors drawn, never more than the walls could hold at 7 ft a
    /// story: places/ithaca_city/measure.py _stories_whole), and the panel shows it as "stated by the architect" (CheckItem.Stated). Its
    /// words are Ithaca's own STORY (§325-3B), so the count is the one the law means. Blank: not stated, the count is
    /// read from the drawing, and where the drawing allows more than one count the row needs review.</summary>
    public static readonly MarkDefinition Stories = new(
        "Gordium: Stories", new("bf758947-8ee4-490c-a499-dee706a6f1e7"), MarkValueKind.Integer, MarkBinding.Instance,
        [ProjectInformation], "facts.stories",
        "A count: the building's number of stories as local zoning counts them (not the building code's stories above grade plane; City of Ithaca: §325-3B STORY: from one floor level to the next floor or the roof; counted at the main entrance side, §325-8A Column 8). " +
        "In Ithaca, a basement counts when the floor above it is more than 6 ft above the grade plane or more than 12 ft above the finished ground at any point; a cellar never counts; " +
        "a mezzanine doesn't; an attic doesn't when unfinished and without human occupancy. A whole number, 1 or more: kept only within what the drawing allows. " +
        "Blank: the count is read from the drawing, and needs review where the drawing allows more than one.");

    // ---- which New York code governs the building (design_checker/code_scope.py; docs/decisions/2026-11-22_which_ny_code.md):
    // on Project Information, the architect's statements, sent as the interior description's `building` block. Each is
    // optional; blank is not stated, and where the decision needs one it says which to fill in (never a guess).

    /// <summary>R101.2's exception, the architect's one real choice of code: Yes applies the Building Code of New York
    /// State to a house the Residential Code covers (<c>building.follows_building_code</c>).</summary>
    public static readonly MarkDefinition FollowsBuildingCode = new(
        "Gordium: Follows the Building Code", new("01405f95-7061-47e2-b2a3-7706747c0817"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.follows_building_code",
        "Yes when this building is designed to the 2025 Building Code of New York State although the Residential Code covers it. RCNYS R101.2 exception: \"Application of the provisions of the Building Code of New York State to the construction, alteration, movement, enlargement, replacement, repair, equipment, use and occupancy, location, removal and demolition of the buildings and structures listed in Section R101.2 is permitted, provided that all applicable provisions of the Building Code of New York State are applied.\" " +
        "Blank or No: Gordium picks the code from the building (a house of three stories or fewer above grade plane: the Residential Code; anything else: the Building Code).");

    /// <summary>The building's stories above grade plane as New York counts them (<c>building.stories_above_grade_plane</c>).</summary>
    public static readonly MarkDefinition StoriesAboveGradePlane = new(
        "Gordium: Stories above grade plane", new("3f5ba80f-f877-49d9-bc47-a86de4a87a19"), MarkValueKind.Integer,
        MarkBinding.Instance, [ProjectInformation], "building.stories_above_grade_plane",
        "A count: the building's stories above grade plane as the NYS Residential Code counts them (R202 STORY ABOVE GRADE PLANE: a story whose floor is entirely above grade plane, or whose floor above is more than 6 ft above grade plane, more than 12 ft above the finished ground at any point, or more than 6 ft above the finished ground for more than half the perimeter; a habitable attic counts, R316.3). " +
        "It decides which code governs (R101.2: not more than three). A whole number, 0 or more (0: no story of the building is a story above grade plane by R202). Blank: Gordium: Stories stands in where nothing is drawn below the ground.");

    /// <summary>Whether each dwelling unit has a separate means of egress (<c>building.separate_means_of_egress</c>).</summary>
    public static readonly MarkDefinition SeparateMeansOfEgress = new(
        "Gordium: Separate means of egress", new("489999a0-b6a0-4d36-a186-a7874e8e78ff"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.separate_means_of_egress",
        "For a building of two dwelling units: Yes when each unit has a separate means of egress (RCNYS R101.2 item 2: \"Detached two-family dwellings in which each dwelling unit has a separate means of egress.\"); No when they share one (then the Building Code governs). Blank: which code governs needs review.");

    /// <summary>Whether every unit of an attached building is a townhouse unit (<c>building.townhouse_units</c>).</summary>
    public static readonly MarkDefinition TownhouseUnits = new(
        "Gordium: Townhouse units", new("81480188-21b7-4786-b2b3-c3da847439c2"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.townhouse_units",
        "For three or more attached units: Yes when every unit is a townhouse unit (RCNYS R202: \"A single-family dwelling unit in a townhouse that extends from foundation to roof, that has a yard or public way on not less than two sides, and has a separate means of egress.\"). Blank: which code governs needs review.");

    /// <summary>Whether people outside the household receive care in the building (<c>building.care_facility</c>).</summary>
    public static readonly MarkDefinition CareFacility = new(
        "Gordium: Care facility", new("58d76f42-7618-4c1c-8765-3af6c45b31d2"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.care_facility",
        "Yes when people outside the household receive custodial, medical or personal care, or day care, in the building (BCNYS 308.2.4, 310.4.1: five or fewer in a dwelling may stay under the Residential Code with a sprinkler system). Yes: which code governs needs review, and 308.5's day care classification is a person's check. No (the building not Group I-4, I-1, I-2 or R-4, its Gordium: Use no day care, nursing home or hospital use, and no room's Gordium: Function or Use a day care, inpatient, outpatient or institutional sleeping area): 308.5's classification flags set aside. Blank: they stay a person's check.");

    /// <summary>The building's occupancy groups (BCNYS Chapter 3), comma separated (<c>building.occupancy_groups</c>).</summary>
    public static readonly MarkDefinition OccupancyGroups = new(
        "Gordium: Occupancy groups", new("ea50d05c-05a2-46b3-aafc-6cbb22bf19ac"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.occupancy_groups",
        "The building's occupancy groups as the 2025 Building Code of New York State classifies them (Chapter 3), separated by commas: " +
        OccupancyGroupWords.Listed + ". The Building Code's egress rules read it (Group I-4 has its own limits). Blank: the rules that turn on the group need review.");

    /// <summary>The building's automatic sprinkler system (<c>building.sprinkler_system</c>).</summary>
    public static readonly MarkDefinition SprinklerSystem = new(
        "Gordium: Sprinkler system", new("4b542577-d04e-463a-87fa-019dbc102374"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.sprinkler_system",
        "The automatic sprinkler system the building is equipped with throughout, one of: " + SprinklerWords.Table.Listed +
        " (BCNYS 903.3.1.1 NFPA 13, 903.3.1.2 NFPA 13R, 903.3.1.3 NFPA 13D). Blank: the limits that change with a sprinkler system need review.");

    // ---- what the Building Code's Chapter 10 egress rules read of the whole building (code_scope.FACTS, the BCNYS
    // rulebook's proposed_measures.yaml): each a Yes/No on Project Information, sent only when set. Yes leaves the limits
    // the fact changes to a person (Gordium doesn't measure them yet); No is the architect's statement that the general
    // limits apply; blank is not stated, and every rule that reads it needs review (never read as No).

    /// <summary>Whether any room or space is used for assembly with fixed seating (<c>building.assembly_fixed_seating</c>,
    /// BCNYS Table 1006.2.1 note c, 1030.8).</summary>
    public static readonly MarkDefinition AssemblyFixedSeating = new(
        "Gordium: Fixed assembly seating", new("717d4f32-6264-46b4-95e7-ffd7668518c4"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.assembly_fixed_seating",
        "Yes when any room or space of the building is used for assembly purposes with fixed seating, in any group (BCNYS Table 1006.2.1 note c: \"c. For a room or space used for assembly purposes having fixed seating, see Section 1030.8.\"). " +
        "Yes: a person checks the exits, common path and travel such a room changes (1030.7 measures its travel along the aisles, never over or on the seats; 1030.8 limits its common path from any seat). No: there is none. Blank: the rules that turn on it need review.");

    /// <summary>Whether the building holds a space the Building Code gives its own exits or travel limit
    /// (<c>building.special_egress_spaces</c>, BCNYS 1006.2.2, Table 1017.2 note a).</summary>
    public static readonly MarkDefinition SpecialEgressSpaces = new(
        "Gordium: Special egress spaces", new("8efde5e2-df14-4f88-b8ce-da46285b930d"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.special_egress_spaces",
        "Yes when the building holds any space the Building Code gives its own exits or exit access travel limit: a covered or open mall (402.8), a Group I-2 care suite (407.4.4), a special amusement area (411), an aircraft manufacturing facility (412.6), " +
        "a boiler, incinerator or furnace room, a refrigeration machinery room, a refrigerated room or an electrical room (1006.2.2.1 to 1006.2.2.4), a vehicular ramp (1006.2.2.5), a temporary structure (3103.4) or a pedestrian walkway (3104.9). " +
        "BCNYS 1006.2.2: \"The numbers, configuration and types of components of exits or access to exits shall be provided in the uses described in Sections 1006.2.2.1 through 1006.2.2.6.\" " +
        "A room whose Gordium: Function is Mall building (covered or open) makes it Yes, whatever this says. " +
        "Yes: a person checks the limits those spaces change. No: the building has none of them. Blank: the rules that turn on it need review.");

    /// <summary>Whether a Group M store has merchandise pads (<c>building.merchandise_pads</c>, BCNYS 1018.4).</summary>
    public static readonly MarkDefinition MerchandisePads = new(
        "Gordium: Merchandise pads", new("90d6a3a4-6f52-487c-b98b-21ea864dee45"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.merchandise_pads",
        "Yes when a Group M store in the building has merchandise pads (areas of display elements with aisle accessways among them). BCNYS 1018.4: \"The common path of egress travel shall not exceed 30 feet (9144 mm) from any point in the merchandise pad.\" (75 ft for not more than 50 occupants). " +
        "Yes: a person checks that common path (the pads aren't marked in the model). No: there are none. Blank: the rules that turn on it need review.");

    /// <summary>Whether the design takes the exterior egress balcony increase (<c>building.egress_balcony_increase_taken</c>,
    /// BCNYS 1017.2.1).</summary>
    public static readonly MarkDefinition EgressBalconyIncrease = new(
        "Gordium: Egress balcony increase", new("3f260842-2450-44da-902d-3e066984a521"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.egress_balcony_increase_taken",
        "Yes when the design relies on BCNYS 1017.2.1's exterior egress balcony increase: up to 100 ft more exit access travel where the last portion of the exit access leading to the exit is on an exterior egress balcony. " +
        "Yes: a travel distance over the table's limit but within the increase is checked by a person. No: the design doesn't take it, so Table 1017.2's limits apply as they are. Blank: the rules that turn on it need review.");

    /// <summary>Whether the building's Group R-2 consists of sleeping units, not dwelling units
    /// (<c>building.r2_sleeping_units</c>, BCNYS Tables 1006.3.4(1) and (2), notes b and c).</summary>
    /// Three words, never a Yes/No (review round 3: a Yes/No once set can't be cleared back to blank, so a building of
    /// both kinds, which neither table fits, had no answer to give): see <see cref="R2UnitWords"/>.
    public static readonly MarkDefinition R2SleepingUnits = new(
        "Gordium: R-2 sleeping units", new("b8d986fc-ae44-428a-8740-0937a6a8197a"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.r2_sleeping_units",
        "For a Group R-2 building, what its Group R-2 units are, one of: " + R2UnitWords.Table.Listed + ". It chooses which table limits a Group R-2 story with one exit: All sleeping units (a dormitory, a boarding house), Table 1006.3.4(2); All dwelling units (apartments), Table 1006.3.4(1); Both: neither table fits every story, so both tables' one-exit rows need review. " +
        "BCNYS Table 1006.3.4(1) note b: \"This table is used for Group R-2 occupancies consisting of dwelling units. For Group R-2 occupancies consisting of sleeping units, use Table 1006.3.4(2).\" " +
        "Blank: the one-exit rows for Group R-2 need review, under both tables.");

    /// <summary>Whether the building has emergency escape and rescue openings per BCNYS 1031
    /// (<c>building.emergency_escape_openings_1031</c>, Tables 1006.3.4(1) and (2) note a).</summary>
    public static readonly MarkDefinition EscapeOpenings1031 = new(
        "Gordium: 1031 escape openings", new("298cd307-3a3f-4c2f-a12d-e8fe3d31b4f6"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.emergency_escape_openings_1031",
        "For a Group R-2 building: Yes only when it is provided with emergency escape and rescue openings in accordance with Section 1031 (every sleeping room and basement the section asks for has one that complies with it; Gordium doesn't check them under the Building Code). " +
        "BCNYS Table 1006.3.4(1) note a: \"Buildings classified as Group R-2 equipped throughout with an automatic sprinkler system in accordance with Section 903.3.1.1 or 903.3.1.2 and provided with emergency escape and rescue openings in accordance with Section 1031.\" " +
        "Yes: a Group R-2 story may then have one exit within the table's limits. No: it may not under that row. Blank: those rows need review.");

    /// <summary>Whether the building has outdoor areas its occupants use (<c>building.occupied_outdoor_areas</c>,
    /// BCNYS 1004.7).</summary>
    public static readonly MarkDefinition OccupiedOutdoorAreas = new(
        "Gordium: Occupied outdoor areas", new("5be49bb1-7c0f-4eea-a360-c6b47d2e9dad"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.occupied_outdoor_areas",
        "Yes when the building has yards, patios, occupiable roofs, courts or similar outdoor areas its occupants can reach and use. " +
        "BCNYS 1004.7: \"Yards, patios, occupiable roofs, courts and similar outdoor areas accessible to and usable by the building occupants shall be provided with means of egress as required by this chapter.\" " +
        "Yes: their means of egress and the occupant load the building official assigns them are a person's check (outdoor areas aren't drawn for Gordium). No: there are none. Blank: that check needs review.");

    /// <summary>Whether the design takes BCNYS 1004.5.1's increased occupant load (<c>building.occupant_load_increased</c>).</summary>
    public static readonly MarkDefinition OccupantLoadIncreased = new(
        "Gordium: Occupant load increased", new("64b5a6c7-d4ae-4424-b7e1-2c041b09d02a"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.occupant_load_increased",
        "Yes when the design takes BCNYS 1004.5.1's increased occupant load: more occupants than Table 1004.5's factors give, every other requirement met for that number, at most one occupant per 7 sq ft of occupiable floor space. " +
        "No: the design takes no increase, so each room's occupant load is Table 1004.5's alone. Yes or blank: each room's larger reading is at least its area / 7 (the most 1004.5.1 allows), so a rule an increase could fail needs review or fails, never passes.");

    // ---- groups 4 and 5's (corridors, 1020; egress capacity, 1005.3): what the corridor rules read of the building

    /// <summary>Whether another level's occupants reach the building's corridors (<c>building.other_level_egress_into_corridors</c>;
    /// BCNYS 1004.2.2, 1004.2.3, 1005.6): read by the occupant loads (occupant_load.py), never a rule's own measure.</summary>
    public static readonly MarkDefinition OtherLevelsReachCorridors = new(
        "Gordium: Other levels reach corridors", new("63ce1aaf-5fb8-4af6-9c71-730392b78bb4"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.other_level_egress_into_corridors",
        "Yes when any other level's occupants reach a corridor of the building: an unenclosed stairway or ramp, a mezzanine (BCNYS 1004.2.2 adds its occupants to the space below), or stairs converging or discharging into it (1004.2.3, 1005.6). " +
        "Yes: a corridor's occupant load is worked out by hand (the story's doesn't bound it). No: none does, so each corridor's load lies between none and its whole story's. Blank: worked out by hand, as for Yes.");

    /// <summary>Whether the building is or holds an ambulatory care facility (<c>building.ambulatory_care_facility</c>,
    /// BCNYS 202, Section 422, Tables 1020.2 and 1020.3).</summary>
    public static readonly MarkDefinition AmbulatoryCareFacility = new(
        "Gordium: Ambulatory care facility", new("2a31e2c4-cf29-4ac4-9c57-a41ca85748b3"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.ambulatory_care_facility",
        "Yes when the building is or holds an ambulatory care facility (BCNYS 202 AMBULATORY CARE FACILITY, Section 422: outpatient care where patients may be rendered incapable of self-preservation, Group B). " +
        "Table 1020.3 asks 72 in for its corridors and areas serving stretcher traffic, which the model doesn't show; Section 422 asks its fire partition from adjacent corridors (422.2) and its smoke compartments (422.3). Yes: Section 422's flags, a Group B corridor under 72 in and an unrated Group B corridor (Table 1020.2) are a person's check. No: none of them. Blank: those checks need review.");

    /// <summary>Whether any corridor is inside a dwelling or sleeping unit (<c>building.corridors_within_dwelling_units</c>,
    /// BCNYS 1020.2 exception 2, Table 1020.3).</summary>
    public static readonly MarkDefinition CorridorsWithinDwellingUnits = new(
        "Gordium: Corridors within dwelling units", new("a61d6738-cc50-4a7a-bf34-eb258e6b55d7"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.corridors_within_dwelling_units",
        "Yes when any corridor of the building is inside a dwelling unit or sleeping unit. BCNYS 1020.2 exception 2: \"A fire-resistance rating is not required for corridors contained within a dwelling unit or sleeping unit in an occupancy in Groups I-1 and R.\" (Table 1020.3 also asks only 36 in within a dwelling unit.) " +
        "Yes: a corridor short of the rating or the width is a person's check (which corridors are inside a unit isn't shown). No: none is, so the table's rating and width apply to every corridor, and a door onto a corridor gets none of BCNYS 1010.1.1's exceptions for doors inside a dwelling unit (exceptions 1, 4, 6, 7: its width and height are held to the full size). Blank: those checks need review.");

    /// <summary>Whether the building has an emergency voice/alarm communication system per BCNYS 907.5.2.2
    /// (<c>building.emergency_voice_alarm_system</c>; 1005.3.1 and 1005.3.2 exception 1).</summary>
    public static readonly MarkDefinition EmergencyVoiceAlarm = new(
        "Gordium: Emergency voice/alarm system", new("f4184d32-275e-4423-90c6-66a2e4d247ee"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.emergency_voice_alarm_system",
        "Yes only when the building is equipped throughout with an emergency voice/alarm communication system in accordance with BCNYS Section 907.5.2.2. A system in only part of the building: No. " +
        "With an automatic sprinkler system throughout too (NFPA 13; NFPA 13R only where it counts as a 903.3.1.2 system: Group R alone, four or fewer stories and Gordium: 13R heights within limits Yes), BCNYS 1005.3.1 and 1005.3.2 exception 1 lower the egress capacity factors (other than Groups H and I-2): 0.15 in per occupant for corridors and other components, 0.2 in for stairways. " +
        "No: the full factors (0.2 in and 0.3 in). Blank: a capacity met only at the lower factor needs review.");

    /// <summary>Whether the building has a mezzanine (<c>building.mezzanines</c>, BCNYS 505.2): read by the occupant
    /// loads' ceiling (occupant_load.py), never a rule's own measure.</summary>
    public static readonly MarkDefinition Mezzanines = new(
        "Gordium: Mezzanines", new("c2f4615d-5335-49cc-a997-311bac414fbd"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.mezzanines",
        "Yes when the building has a mezzanine: BCNYS 202 MEZZANINE: \"An intermediate level or levels between the floor and ceiling of any story and in accordance with Section 505.\" " +
        "Its occupants add to a room on an adjacent level (1004.2.2), so with no room function set Gordium bounds a story's occupant load by its floor area alone only where the building has none. " +
        "No: there is none (with the other facts that bound stated, a story holds at most one occupant per 5 sq ft of it). Yes: no such bound. Blank: no such bound, and asked where No would settle a rule.");

    /// <summary>Whether any area's occupant load is counted by something other than its floor area
    /// (<c>building.loads_not_by_area</c>, BCNYS Table 1004.5's rows with no factor): read by the occupant loads'
    /// ceiling (occupant_load.py), never a rule's own measure.</summary>
    public static readonly MarkDefinition LoadsNotByArea = new(
        "Gordium: Loads not by area", new("501f87dd-fbc9-4ab6-8478-301feeb6d0a8"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.loads_not_by_area",
        "Yes when any room or area of the building has an occupant load Table 1004.5 counts by something other than its floor area, whatever its use or group: fixed seats or benches, bowling lanes (Table 1004.5: 5 persons for each lane), a concentrated business use such as a call center or trading floor (1004.8: the actual occupant load as approved), or a covered or open mall (402.8.2). BCNYS 1004.6: \"For areas having fixed seats and aisles, the occupant load shall be determined by the number of fixed seats installed therein.\" " +
        "No: there is none (with the other facts that bound stated, a story holds at most one occupant per 5 sq ft of it). Yes: no such bound. Blank: no such bound, and asked where No would settle a rule.");
    /// <summary>Whether the building is a high-rise or more than 420 ft in building height (<c>building.high_rise_building</c>,
    /// BCNYS 202 HIGH-RISE BUILDING, Section 403: 403.2.2, 403.5.2).</summary>
    public static readonly MarkDefinition HighRiseBuilding = new(
        "Gordium: High-rise building", new("50749eaa-b331-40c1-af60-c1bf02acbc28"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.high_rise_building",
        "Yes when the building is a high-rise, or more than 420 ft in building height. BCNYS 202: \"A building with an occupied floor or occupiable roof located more than 75 feet (22 860 mm) above the lowest level of fire department vehicle access.\" " +
        "The model can't show where fire trucks reach the building, so Gordium never decides it; its question may give the model's height over the lowest finished ground as a hint. " +
        "Yes: Section 403's requirements are a person's check, and outside Group R-2 a story with no more exits than 1006.3 asks needs review (403.5.2: one more interior exit stairway over 420 ft). No: neither. Blank: as for Yes.");

    /// <summary>Whether a floor level used for human occupancy is more than 30 ft below the lowest level of exit
    /// discharge (<c>building.underground_building</c>, BCNYS 405.1, 405.7.1).</summary>
    public static readonly MarkDefinition UndergroundBuilding = new(
        "Gordium: Underground building", new("0b116213-0d7e-4e3c-b03b-e71a9f387d05"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.underground_building",
        "Yes when a floor level used for human occupancy is more than 30 ft below the finished floor of the lowest level of exit discharge. BCNYS 405.1: \"The provisions of Sections 405.2 through 405.9 apply to building spaces having a floor level used for human occupancy more than 30 feet (9144 mm) below the finished floor of the lowest level of exit discharge.\" " +
        "Yes: Section 405's requirements are a person's check, and a story with one exit needs review (405.7.1: two exits on each floor level). No: none. Blank: as for Yes.");

    // Chapter 4 part f's three facts and section group 9h's (docs/decisions/2026-11-28_revit_marks_building_facts.md,
    // PR A): stated facts the rules already read, asked by name until now. The model never rules one out (a model may
    // hold only some floors, a hangar may be Group U and a tower Group B, a service corridor looks like any corridor),
    // so No is the architect's alone; a room's Gordium: Function can only add a Yes (code_scope.building_measures).

    /// <summary>Whether the building has a stage, a platform or a technical production area
    /// (<c>building.stages_or_platforms</c>, BCNYS 202, 410.5, 410.5.3.3).</summary>
    public static readonly MarkDefinition StagesOrPlatforms = new(
        "Gordium: Stages or platforms", new("5ce6a3b6-e5f6-4e2f-9493-04a3317962a0"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.stages_or_platforms",
        "Yes when the building has a stage, a platform or a technical production area. BCNYS 202 STAGE: \"A space within a building utilized for entertainment or presentations, which includes overhead hanging curtains, drops, scenery or stage effects other than lighting and sound.\" " +
        "PLATFORM: a raised area within a building used for worship, the presentation of music, plays or other entertainment, the head table for special guests, the raised area for lecturers and speakers, boxing and wrestling rings, theater-in-the-round stages and similar purposes, with no overhead hanging curtains, drops, scenery or stage effects other than lighting and sound (horizontal sliding curtains are allowed). " +
        "TECHNICAL PRODUCTION AREA: \"Open elevated areas or spaces intended for entertainment technicians to walk on and occupy for servicing and operating entertainment technology systems and equipment. Galleries, including fly and lighting galleries, gridirons, catwalks, and similar areas are designed for these purposes.\" " +
        "A room whose Gordium: Function is Stage or platform makes it Yes, whatever this says. " +
        "Yes: Section 410.5's means of egress are a person's check, and in Groups R-2, R-3 and R-4 a space that would pass Table 1006.2.1 with a common path over 100 ft (up to its 125 ft) needs review (410.5.3.3). No: there is none, so those are set aside. Blank: as for Yes.");

    /// <summary>Whether the building is or holds an aircraft-related occupancy (<c>building.aircraft_related_occupancy</c>,
    /// BCNYS Section 412: 412.2.2, 412.4.2, 412.6, 412.7.3; 905.3.5).</summary>
    public static readonly MarkDefinition AircraftRelatedOccupancy = new(
        "Gordium: Aircraft-related occupancy", new("ee2e811c-ae68-49d3-9423-adabbc484b10"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.aircraft_related_occupancy",
        "Yes when the building is or holds an airport traffic control tower, an aircraft hangar (a residential aircraft hangar too), an aircraft paint hangar, an aircraft manufacturing facility, a heliport or a helistop (BCNYS Section 412), whatever its occupancy group: a hangar may be Group U, a tower Group B. A room whose Gordium: Function is Aircraft hangar makes it Yes, whatever this says. " +
        "Yes: Section 412's means of egress and 905.3.5's standpipes for a rooftop heliport or helistop are a person's check, and in Group U a space with one exit that would pass Table 1006.2.1 needs review (BCNYS 412.4.2, a residential aircraft hangar: \"A hangar shall provide two means of egress.\" A door into the dwelling counts as only one of them). No: there is none, so those are set aside. Blank: as for Yes.");

    /// <summary>Whether the building has a service corridor (<c>building.service_corridors</c>, BCNYS 202, 415.11.3.3,
    /// 415.11.3.4).</summary>
    public static readonly MarkDefinition ServiceCorridors = new(
        "Gordium: Service corridors", new("dbfc23b8-3106-4f5e-a9bb-e40da891f5c8"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.service_corridors",
        "Yes when the building has a service corridor. BCNYS 202 SERVICE CORRIDOR: \"A fully enclosed passage used for transporting HPM and purposes other than required means of egress.\" (HPM: hazardous production materials, in a Group H-5 fabrication building.) " +
        "Yes: in Group H-5 or a building of two or more groups, 415.11.3.3's and 415.11.3.4's service corridor sections are a person's check, and a corridor's capacity needs review; in Group H-5, a travel distance over 75 ft, a story with one exit, a dead end over 4 ft and a corridor's width need review too. No: there is none, so those are set aside. Blank: as for Yes.");

    /// <summary>Whether any room or space is used for assembly purposes, whatever the building's group
    /// (<c>building.assembly_spaces</c>, BCNYS 1030.1; 303.1.1 and 303.1.2). Also Yes from a room's Function
    /// (<c>code_scope.assembly_spaces_from_rooms</c>), whatever the mark says.</summary>
    public static readonly MarkDefinition AssemblySpaces = new(
        "Gordium: Assembly spaces", new("ed28622b-f010-4974-be91-5fabeaf65a6f"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.assembly_spaces",
        "Yes when any room or space of the building is used for assembly purposes, whatever the building's occupancy group (BCNYS 303.1.1 and 303.1.2 put a small assembly room in Group B or in the main occupancy). BCNYS 1030.1: \"A room or space used for assembly purposes that contains seats, tables, displays, equipment or other material shall comply with this section.\" " +
        "Yes: Section 1030's assembly checks are a person's check whatever the group, and where no room's Gordium: Function shows an assembly use or one that may be (below), any story may seat people served by aisles, so the common path, travel distance and exit count rows that turn on seating need review. " +
        "No: the building has none; then, in a building stated as one group other than Group A, with Gordium: Fixed assembly seating No too, Section 1030's checks are set aside (Group E keeps 903.2.1.5.1's). A room whose Gordium: Function is one of Table 1004.5's Assembly rows makes it Yes, whatever this says; one that may be used for assembly (a courtroom, a library reading room, an exercise room, a rink or pool, a stage or platform, an airport waiting area) means a No is not read. " +
        "Blank: the checks that turn on it need review.");

    /// <summary>Whether the building is equipped throughout with a manual fire alarm system that activates the occupant
    /// notification system per BCNYS 907.5 (<c>building.manual_fire_alarm_system</c>; the building facts' marks, PR B):
    /// sets aside the 907.2 sections whose only requirement is that system.</summary>
    public static readonly MarkDefinition ManualFireAlarmSystem = new(
        "Gordium: Manual fire alarm system", new("3c5000c1-8c14-497b-bea7-94c8f5397204"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.manual_fire_alarm_system",
        "Yes when the building is equipped throughout with a manual fire alarm system that activates the occupant notification system in accordance with BCNYS Section 907.5 (manual fire alarm boxes, to NFPA 72). " +
        "Yes: the sections that require only that system show as Met (as you stated): Group A (907.2.1, in a building stated as one group: with two or more, Group E's assembly portions have Group E's system, a person's check), Group B (907.2.2), Group F (907.2.4), Group M (907.2.7.1), Group R-1 (907.2.8.1), Group R-2 (907.2.9.1) and Group S public and self-storage (907.2.10.1). " +
        "Groups E, H and I's sections ask more (a voice/alarm system, smoke detection) and stay a person's check. A system in only part of the building, or one whose boxes an exception leaves out: leave it blank. " +
        "No: there is none; each of those sections is a person's check (where it applies turns on floors, loads and units the model may not hold). Blank: as for No.");

    /// <summary>The building's standpipe system by its NFPA 14 class (<c>building.standpipe_system</c>, one of
    /// <see cref="StandpipeWords"/>; the building facts' marks, PR B): 905.3.1's rule, and the flags that bind a system
    /// provided (905.3.7, 905.4 to 905.4.2).</summary>
    public static readonly MarkDefinition StandpipeSystem = new(
        "Gordium: Standpipe system", new("0b8e1e05-9838-44f4-b859-b18e0455e851"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.standpipe_system",
        "The building's standpipe system by its NFPA 14 class, one of: " + StandpipeWords.Table.Listed + " (Class I: 2 1/2 in hose connections for the fire department; Class II: 1 1/2 in hose stations; Class III: both). " +
        "None: no standpipe anywhere in the building. A class: that class throughout the building. Standpipes in only part of the building, or of two classes: leave it blank. " +
        "BCNYS 905.3.1: Class III throughout where four or more stories are above or below grade plane, or the highest or lowest story is more than 30 ft above or below fire department vehicle access; its exceptions allow Class I (a building sprinklered throughout per 903.3.1.1 or 903.3.1.2, Groups B and E, parking garages, sprinklered basements, hose lines not used by trained personnel or the fire department), never none. " +
        "Where 905.3's exceptions are ruled out (no Group R-3, no Group R-2 townhouses): Class III passes it; Class I passes where the building is stated sprinklered throughout with NFPA 13, or with an NFPA 13R system that counts per 903.3.1.2 (Group R alone, four stories or fewer above grade plane stated, Gordium: 13R heights within limits Yes, not a Group R-2 high-rise), or is stated as one group, B or E, else a person checks; None or Class II fails with four or more stories above grade plane stated (a person checks in a building of two or more groups with a Group R occupancy), else a person checks. " +
        "None also sets aside the sections that bind a system provided (905.3.7, 905.4.2), and None or Class II those for Class I hose connections (905.4, 905.4.1). Blank: each needs review.");

    /// <summary>The building's type of construction as BCNYS 602 classifies it (<c>building.construction_type</c>, one of
    /// <see cref="ConstructionTypeWords"/>; Chapters 5 and 6, docs/decisions/2026-12-15_ny_building_chapters_5_6.md,
    /// B2). Optional: blank holds back only the rules that read it.</summary>
    public static readonly MarkDefinition ConstructionType = new(
        "Gordium: Construction type", new("d1619da8-0b5b-409d-9171-042579778356"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.construction_type",
        "The building's type of construction, as the drawings state it, one of: " + ConstructionTypeWords.Table.Listed + ". " +
        "BCNYS 602.1 classifies every building in one of the five types of 602.2 to 602.5 (Types I and II: noncombustible; III: noncombustible exterior walls; IV-A, IV-B and IV-C: mass timber or noncombustible; IV-HT: heavy timber; V: any material): \"The building elements shall have a fire-resistance rating not less than that specified in Table 601 and exterior walls shall have a fire-resistance rating not less than that specified in Table 705.5.\" " +
        "Chapter 5's Tables 504.4 (the stories above grade plane allowed) and 506.2 (the area allowed per story) read it, and so does Table 504.3 (the height in feet allowed); Table 601's rating of each building element will too. Gordium never works it out from the model. " +
        "Blank: optional; only the rules that read the type need review. " +
        "A building of more than one type (parts separated by fire walls, 503.1 and 706.1, or drawings that say, for example, Type IIIB and Type VB): choose " + ConstructionTypeWords.MoreThanOne + "; every rule that reads the type is then a person's check, never one type's limits for the whole building.");

    /// <summary>Whether any story has areas under the roof or the floor above with no surrounding walls
    /// (<c>building.unwalled_covered_areas</c>; Chapters 5 and 6's B3 part 2: 202 AREA, BUILDING counts them).</summary>
    public static readonly MarkDefinition UnwalledCoveredAreas = new(
        "Gordium: Covered areas without walls", new("9c4cf06a-b147-4461-ac9a-4c4936805726"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.unwalled_covered_areas",
        "Yes when any story has areas with no surrounding walls under the roof or the floor above: a canopy, a covered porch or carport, a loading dock under a roof, balconies under the floor above. " +
        "BCNYS 202 AREA, BUILDING: \"Areas of the building not provided with surrounding walls shall be included in the building area if such areas are included within the horizontal projection of the roof or floor above.\" " +
        "Gordium measures each story's area within its exterior walls, so it can't add them. Yes: a story within Table 506.2's area per story needs review, a person adding them. No: the measured area is the story's. Blank: as for Yes, never a pass.");

    /// <summary>Whether the building uses an exception Chapters 4 and 5 give beyond the height, story and area tables (503.1.1, 406.5.4, 402, 412.2.1.1, 426.1.1, Table 506.2's note i and Appendix C, 507, Section 510)
    /// (<c>building.special_height_area_provisions</c>; Chapters 5 and 6's B3).</summary>
    public static readonly MarkDefinition SpecialHeightAreaProvisions = new(
        "Gordium: Special height and area provisions", new("b33628b8-2dc0-4011-a17a-65e5ce7ac634"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.special_height_area_provisions",
        "Yes when the building uses an exception the Building Code's Chapters 4 and 5 give beyond Tables 504.3, 504.4 and 506.2 (their note a; 503.1): 503.1.1's exemption for special industrial occupancies, 406.5.4.1's and 406.5.5's open parking garages by tiers, 402's mall buildings, 412.2.1.1's airport traffic control towers, 426.1.1's grain elevators, Table 506.2's note i (a one-story greenhouse) and Appendix C's agricultural buildings (Table C102.1), 504.1's exception for one-story aircraft hangars and aircraft manufacturing buildings, Section 507's unlimited area buildings (507.4 exception 1's rack storage too), or one of Section 510's special provisions (510.2: buildings above a 3-hour horizontal assembly over a Type IA building; 510.3 to 510.9: parking garages beneath or above, multiple buildings above, and Groups R-1 and R-2 of Types IIIA and IIA). " +
        "Their conditions aren't in the model, so Gordium never decides them. " +
        "Yes: a building over Chapter 5's limits (Table 504.3's height, Table 504.4's stories, Table 506.2's area per story) needs review, a person checking the provision. No: over the limits fails. Blank: as for Yes, never a fail.");

    // ---- the where-provided features (docs/decisions/2026-12-01_where_provided_features.md): each something the
    // building may not have at all, whose Building Code rules apply only where it has it. Yes: those rules stay a
    // person's check. No: only the rules whose law applies solely where the building has one are set aside (not
    // applicable, resting on the statement, never a pass); where the model shows one, the No isn't taken and those rows
    // say so. Blank: they need review. Each is asked on Setup only where it would change a row (setup_facts.py).

    private static string FeatureWords(string has, string rules) =>
        $"Yes when the building has {has}. " + rules + " " +
        "No: there is none, so those checks are set aside as not applicable, resting on your statement (never a pass); where the model shows one, the No isn't taken and the checks say so. Blank: they need review.";

    /// <summary>Fire-rated glazing (<c>building.fire_rated_glazing</c>, BCNYS 716).</summary>
    public static readonly MarkDefinition FireRatedGlazing = new(
        "Gordium: Fire-rated glazing", new("808fc6de-013d-4969-af54-d4905fdd611e"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.fire_rated_glazing", FeatureWords("a fire window, or any glass, rated or not, in a fire door (20-minute corridor and smoke barrier doors included), its sidelights or its transom",
        "BCNYS 716.1.2, 716.2.5 and 716.3 govern fire-rated glazing and fire windows: their testing, labels, sizes and where each is permitted. Table 716.1(3) (the rating every window in a rated wall needs, and the walls where none is permitted) and 716.3.4 (the rating of exterior wall openings 705 requires protected) stay whatever this says."));

    /// <summary>Fire shutters, curtains and special fire doors (<c>building.special_fire_protectives</c>, BCNYS 716).</summary>
    public static readonly MarkDefinition SpecialFireProtectives = new(
        "Gordium: Fire shutters or special fire doors", new("df1051b8-b980-4a9a-8f58-1da916dd1826"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.special_fire_protectives", FeatureWords("a fire shutter (swinging or rolling), a fire protective curtain, a vertical sliding or rolling steel fire door, a horizontal sliding fire door or an oversized fire door (one larger than the largest size its listing was tested at)",
        "BCNYS 716.2.6.7, 716.2.7, 716.2.8, 716.2.9.2, 716.2.9.6 and 716.4 govern them."));

    /// <summary>Smoke barriers (<c>building.smoke_barriers</c>, BCNYS 709).</summary>
    public static readonly MarkDefinition SmokeBarriers = new(
        "Gordium: Smoke barriers", new("f40e7f25-b297-4e5d-899d-daea091597f8"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.smoke_barriers", FeatureWords("a smoke barrier (BCNYS 202: a wall, floor or ceiling assembly designed to restrict the movement of smoke), dividing smoke compartments or enclosing an area of refuge or an elevator lobby among them",
        "BCNYS 709, 711.2.4.4, 714.5.4 and Table 716.1(2)'s smoke barrier doors govern them."));

    /// <summary>Smoke partitions (<c>building.smoke_partitions</c>, BCNYS 710).</summary>
    public static readonly MarkDefinition SmokePartitions = new(
        "Gordium: Smoke partitions", new("1cace5c1-95e1-4bd6-91e3-b8ba0a7623ac"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.smoke_partitions", FeatureWords("a smoke partition (BCNYS 202, 710)",
        "BCNYS 710 governs them (710.8's smoke dampers stay: 509.4.2 asks them of incidental-use walls too). A corridor marked Gordium: Smoke partition walls Yes is one."));

    /// <summary>Elevators, escalators, moving walks and platform lifts (<c>building.elevators</c>).</summary>
    public static readonly MarkDefinition ElevatorsOrLifts = new(
        "Gordium: Elevators or lifts", new("be81f562-d5cd-4675-9797-0f8a2296f065"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.elevators", FeatureWords("an elevator (a private residence elevator included), an escalator, a moving walk or a platform lift",
        "BCNYS 1003.7, 1009.4, 1009.5, 1009.8, 1010.2.14, 1020.2.1, 1023.10, 708.4.1 and 710.4.1 govern them and their lobbies (1009.8.1, 1009.8.2 and 1009.11 stay: 1010.2.4 item 8 asks a two-way system at a locked door from an outdoor area too); an elevator's hoistway is a shaft (Gordium: Shafts or floor openings). 1009.2.1, which requires an elevator in some buildings, stays whatever this says."));

    /// <summary>Areas of refuge and exterior areas for assisted rescue (<c>building.areas_of_refuge</c>, BCNYS 1009).</summary>
    public static readonly MarkDefinition AreasOfRefuge = new(
        "Gordium: Areas of refuge", new("80979b94-b11e-4c99-aa90-db81c29a6f9d"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.areas_of_refuge", FeatureWords("an area of refuge or an exterior area for assisted rescue",
        "BCNYS 1009.6, 1009.7.1, 1009.7.3 and 1009.9 govern them. 1009.7, which requires an exterior area for assisted rescue where the exit discharge isn't accessible, and 1009.10's directional signs stay whatever this says."));

    /// <summary>Shafts and other vertical openings (<c>building.shafts_or_floor_openings</c>, BCNYS 712, 713).</summary>
    public static readonly MarkDefinition ShaftsOrFloorOpenings = new(
        "Gordium: Shafts or floor openings", new("f3bc4df7-b9dd-438b-bfa8-57dd169d9c80"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.shafts_or_floor_openings", FeatureWords("a shaft (a duct, chute or elevator or dumbwaiter hoistway enclosure) or any other opening through a floor or roof, an open stair inside a unit, a two-story space and an exit access stairway enclosed per BCNYS 1019.3 among them, other than the enclosures of its interior exit stairways and ramps (1023; a pipe or duct penetration protected per 714 isn't one)",
        "BCNYS 713 (and 712.1.9's two-story openings) govern them; with an elevator stated (Gordium: Elevators or lifts), they stay (its hoistway is one). 713.1's enclosure of the interior exit stairways, and 713.12's top enclosure (an exit stair enclosure may end at one, 707.5), stay whatever this says."));

    /// <summary>Exit passageways (<c>building.exit_passageways</c>, BCNYS 1024).</summary>
    public static readonly MarkDefinition ExitPassageways = new(
        "Gordium: Exit passageways", new("344e10ae-9469-4fd3-8ca5-b81243f03285"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.exit_passageways", FeatureWords("an exit passageway (BCNYS 202, 1024), a stair enclosure extended at grade to the outside door included (1023.1, 1023.3)",
        "BCNYS 1024, 1023.3.1 and 707.3.4 govern them. A door marked an exit into an exit passageway shows one."));

    /// <summary>Horizontal exits (<c>building.horizontal_exits</c>, BCNYS 1026).</summary>
    public static readonly MarkDefinition HorizontalExits = new(
        "Gordium: Horizontal exits", new("62b14ad0-abf4-4da9-b6ce-186037de0c94"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.horizontal_exits", FeatureWords("a horizontal exit (BCNYS 202, 1026)",
        "BCNYS 1026, 707.3.5 and 716.2.5.1.2.1 govern them. A door marked a horizontal exit shows one."));

    /// <summary>Egress balconies (<c>building.egress_balconies</c>, BCNYS 1021).</summary>
    public static readonly MarkDefinition EgressBalconies = new(
        "Gordium: Egress balconies", new("01193b1e-bff9-43be-8004-640a70095394"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.egress_balconies", FeatureWords("an egress balcony (a balcony used for egress purposes, BCNYS 1021): an exterior walkway or breezeway that unit or room doors open onto, and an interior balcony or gallery on the way out, included",
        "BCNYS 1021 governs them; Gordium: Egress balcony increase Yes says there is one. 705.2.3.1 (every combustible balcony or similar projection) and 903.3.1.2.2 (corridors too) stay whatever this says."));

    /// <summary>Exterior exit stairways and ramps (<c>building.exterior_exit_stairways</c>, BCNYS 1027).</summary>
    public static readonly MarkDefinition ExteriorExitStairways = new(
        "Gordium: Exterior exit stairways", new("16c81cc4-83f9-4b4b-a70c-51fb4a1d9108"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.exterior_exit_stairways", FeatureWords("an exterior exit stairway or ramp (BCNYS 202, 1027)",
        "BCNYS 1027 governs them. A door marked an exit to an exterior exit stair or ramp shows one."));

    /// <summary>Smoke control and pressurization (<c>building.smoke_control_system</c>, BCNYS 909).</summary>
    public static readonly MarkDefinition SmokeControl = new(
        "Gordium: Smoke control or pressurization", new("a0bc7fef-8fed-4e42-8224-d15e84becc24"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.smoke_control_system", FeatureWords("a smoke control system, or a pressurized stairway, ramp, vestibule or elevator hoistway",
        "BCNYS 909.20 governs them (909.6.3 holds every pressurized stairway or hoistway to 909.20); its checks are set aside only with Gordium: Smokeproof enclosures None too and the building stated not underground, not a high-rise and not aircraft-related (no section can then require a smokeproof enclosure, 1023.12). 909.1 (a smoke control system wherever another section requires one) and the requirements to provide them (1023.12, 403.5.4, 405.7.2) stay whatever this says."));

    /// <summary>Special rooms and uses, one checklist (<c>building.special_rooms_or_uses</c>).</summary>
    public static readonly MarkDefinition SpecialRoomsOrUses = new(
        "Gordium: Special rooms or uses", new("aa7ef894-e0ab-4a35-961a-11b3ff811fd3"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.special_rooms_or_uses", FeatureWords("any of these: cellulose nitrate (nitrate) film or pyroxylin plastics over 100 lb (BCNYS 903.2.5.3); tire storage over 20,000 cu ft (903.2.9.2); commercial motor vehicle storage (903.2.10.1); a mechanical-access enclosed parking garage (903.2.10.2); a rubbish or linen chute (903.2.11.2); ducts conveying hazardous exhaust or flammable or combustible materials, dust collection included (903.2.11.4); a commercial kitchen exhaust hood (903.2.11.5); a marina or boatyard (905.3.6); college or university student or staff housing (907.2.9.3); lithium battery storage (907.2.10.2); a hotel, motel or lodging house (BCNYS 202: a one-family dwelling with rooms rented out counts) (907.2.11.8); a room with electrical equipment of 800 amperes or more, a transformer vault, or a room for batteries, energy storage or a modular data center (1010.2.8.2); a correctional or detention facility (1010.2.15); a screened porch or deck (1015.5); serviceable equipment (a rooftop or balcony condenser among it) or a roof hatch within 10 ft of a roof edge or the open side of a balcony, deck or other walking surface (1015.6, 1015.7); or lockers of wood, plastic or another combustible material (806.8)",
        "Each of those sections applies only where its room or use is. 903.2.11.6's table of other sections' sprinkler requirements stays whatever this says."));

    /// <summary>Special interior finishes, one checklist (<c>building.special_interior_finishes</c>, BCNYS 802, 803).</summary>
    public static readonly MarkDefinition SpecialInteriorFinishes = new(
        "Gordium: Special interior finishes", new("4a9affc9-e4d4-48c0-b464-3e9bea550975"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.special_interior_finishes", FeatureWords("any of these as interior finish or trim: foam plastic, insulation included, left exposed or behind only a textile or vinyl facing, or foam plastic trim or mouldings (polyurethane or polystyrene millwork) (BCNYS 802.7, 803.4, 806.6.1); textile or expanded vinyl wall or ceiling coverings, carpet on walls or ceilings included (803.5 to 803.8); high-density polyethylene or polypropylene, toilet partitions included (803.9); a site-fabricated stretch system (803.10); a factory laminated product (plastic-laminate toilet partitions or panelling included) or a site-applied facing or veneer on a wood substrate (803.11, 803.12); or heavy timber (2304.11's sizes, in any construction type, a timber roof deck included) or mass timber, exposed or with a finish applied to its decking or planking (803.3, 803.15.3)",
        "Each of those sections applies only where its material is used."));

    /// <summary>Special door hardware, one checklist (<c>building.special_door_hardware</c>, BCNYS 1010.2).</summary>
    public static readonly MarkDefinition SpecialDoorHardware = new(
        "Gordium: Special door hardware", new("80796bbe-f55c-4f43-8c9f-cb4ff18e01fa"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.special_door_hardware", FeatureWords("a door with any of these: panic or fire exit hardware (BCNYS 1010.2.8.3); a balanced door (1010.2.8.4); egress monitoring or access control (1010.2.9); any electric lock on an egress door (1010.2.10, 1010.2.11, 1010.2.14); a delayed egress lock (1010.2.12); or bolts on the inactive leaf of a pair (Table 1010.2.4)",
        "Each of those sections applies only where its hardware is. 1010.2.4's locks and latches (a dwelling unit door's night latch, dead bolt or chain among them) stay whatever this says. A door whose Gordium: Hardware is panic hardware shows it."));

    /// <summary>Alternative systems and exit signs, one checklist (<c>building.alternative_systems</c>).</summary>
    public static readonly MarkDefinition AlternativeSystems = new(
        "Gordium: Alternative systems or exit signs", new("479d9e3d-c3b1-4a2d-ad18-7897f6b490d1"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.alternative_systems", FeatureWords("any of these: an alternative automatic fire-extinguishing system instead of sprinklers (BCNYS 903.1.1); a fire alarm system's smoke detectors instead of smoke alarms (907.2.11.7); photoluminescent exit signs (1013.5.1); or externally illuminated exit signs (1013.6.2)",
        "Each of those sections applies only where its system or sign is. 1013.6.1's lettering (its words say every exit sign; Gordium's reading, to confirm, is externally lit signs only) and 1013.6.3's 90 minutes of emergency power (2702.2.6 sends every exit sign there) stay whatever this says."));

    /// <summary>Accessory occupancies (<c>building.accessory_occupancies</c>, BCNYS 508.2).</summary>
    public static readonly MarkDefinition AccessoryOccupancies = new(
        "Gordium: Accessory occupancies", new("26ca8078-3c0f-47ed-948b-237bbfc91334"), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation],
        "building.accessory_occupancies", FeatureWords("an accessory occupancy (BCNYS 508.2: a space ancillary to the main occupancy, classified on its own)",
        "BCNYS 508.2.1, 508.2.2 and 508.2.4 govern them."));

    /// <summary>Whether an NFPA 13R system's building is within 903.3.1.2's heights (<c>building.nfpa_13r_heights_within</c>,
    /// BCNYS 903.3.1.2 items 2 and 3): with Group R alone and its stories above grade plane stated four or fewer, Yes
    /// makes a stated 13R system count as one per 903.3.1.2 (code_scope.nfpa_13r_counts).</summary>
    public static readonly MarkDefinition NfpaThirteenRHeights = new(
        "Gordium: 13R heights within limits", new("fb542ab9-5869-4104-8996-2508dc05d9c6"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.nfpa_13r_heights_within",
        "For a building with an NFPA 13R sprinkler system (Gordium: Sprinkler system nfpa_13r). Yes when its Group R occupancy meets BCNYS 903.3.1.2 items 2 and 3. Item 2: \"For other than Group R-2 occupancies, the floor level of the highest story is 30 feet (9144 mm) or less above the lowest level of fire department vehicle access.\" For Group R-2, its roof assembly is less than 45 ft above that level, measured from the lowest required fire vehicle access road surface beside the building to the eave of the highest pitched roof, the intersection of the highest roof to the exterior wall, or the top of the highest parapet, whichever is the greatest distance. Item 3: \"The floor level of the lowest story is 30 feet (9144 mm) or less below the lowest level of fire department vehicle access.\" " +
        "The model can't show where fire trucks reach the building, so Gordium never decides it. " +
        "Yes, with Group R alone and the stories above grade plane stated four or fewer, and not a Group R-2 high-rise: the 13R system counts as one per 903.3.1.2 (Chapter 10's sprinklered allowances). No, in a building of Group R alone (and in a Group R-2 high-rise, whatever this mark says): it doesn't, so no allowance counts it and 903.2.8 fails it. Blank, or a building of Group R beside another group, Group I-1, or a high-rise of a Group R other than R-2: whether it counts isn't known, so every rule resting on it needs review.");

    /// <summary>Whether the level of exit discharge is separated from the areas below at the interior exit stairway's
    /// fire-resistance rating (<c>building.discharge_level_separated_below</c>, BCNYS 1028.2 exceptions 1.2 and 2.1):
    /// construction the architect provides, read where a stair discharges through that level
    /// (model_measurement routes/discharge_level.py).</summary>
    public static readonly MarkDefinition DischargeLevelSeparatedBelow = new(
        "Gordium: Discharge level separated from below", new("3f6b2c1e-8d47-4a95-b0c2-5e9d1a7f4c38"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.discharge_level_separated_below",
        "Yes when the entire area of the level of exit discharge is separated from the areas below by construction conforming to the fire-resistance rating of the interior exit stairway enclosure (BCNYS 1028.2 exceptions 1.2 and 2.1). " +
        "Read only where a stair empties into that level (its lobby, corridor or a vestibule) instead of straight outside: with the other conditions the model shows, Yes lets it count as an exit on the stories above. " +
        "No or blank: it doesn't count, and those stories need review, saying so.");

    /// <summary>Whether the vestibule a stair discharges through is separated from the rest of the level of exit
    /// discharge by a fire partition (<c>building.discharge_vestibule_fire_partition</c>, BCNYS 1028.2 exception 2.3).</summary>
    public static readonly MarkDefinition DischargeVestibuleFirePartition = new(
        "Gordium: Discharge vestibule fire partition", new("9a2e7d4b-1c63-4f8a-a5d0-6b3e8f2c7d91"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.discharge_vestibule_fire_partition",
        "Yes when every vestibule an interior exit stairway discharges through is separated from the remainder of the level of exit discharge by a fire partition constructed in accordance with BCNYS Section 708 (1028.2 exception 2.3). " +
        "Read only where a stair empties into such a vestibule: with its other conditions (at most 10 ft deep and 30 ft long, used only for egress, its own exterior exit door), Yes lets the stair count as an exit on the stories above. " +
        "No or blank: it doesn't.");

    /// <summary>Which interior exit stairways and ramps are smokeproof enclosures per BCNYS 909.20 and 1023.12, one of
    /// <see cref="SmokeproofWords"/> (<c>building.smokeproof_enclosures</c>: All true, None false, Some "some"; the
    /// building facts' marks, PR C): which stairs are smokeproof isn't read from the model's rooms, so the architect
    /// states it. A word, not a Yes/No: a Revit Yes/No can't be cleared back to blank once set, and Some is a real
    /// answer (review round 1 of PR C).</summary>
    public static readonly MarkDefinition SmokeproofEnclosures = new(
        "Gordium: Smokeproof enclosures", new("6a1d8f3e-2b47-4c59-9e0a-7d3c5b81f2a4"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.smokeproof_enclosures",
        "Which of the building's interior exit stairways and ramps are smokeproof enclosures in accordance with BCNYS Sections 909.20 and 1023.12 (a vestibule or an open exterior balcony, or the pressurization alternative of 909.20.4), one of: " + SmokeproofWords.Table.Listed + ". " +
        "All: the requirement that interior exit stairways and ramps be smokeproof enclosures shows as Met (as you stated) (1023.12; 403.5.4 in a high-rise); 909.20's details, 1023.12.1's termination and 1023.12.2's access stay a person's check, and so do 405.7.2 (it asks every required stairway, not only interior exit ones) and 412.2.2.1 (it also asks Section 1011). " +
        "None: 1023.12.1's termination and 1023.12.2's access, a smokeproof enclosure's own, are set aside where no section can require one: the building stated not an underground building, not a high-rise and not an aircraft-related occupancy (405.7.2, 403.5.4 and 412.2.2.1 hold their stairways to 1023.12's requirements); 909.20's checks are set aside only where Gordium: Smoke control or pressurization is No too and no section can require one (the same three statements; 909.6.3 holds every pressurized stairway to them, smokeproof or not); the requirements to provide them always stay (1023.12, 403.5.4, 405.7.2, 412.2.2.1). " +
        "Some: every check shows. Blank: every check shows.");

    /// <summary>The work's alteration level (<c>building.alteration_level</c>, EBCNYS 602 to 604): one of
    /// <see cref="AlterationLevelWords"/>. Part c2 of the Existing Building Code plan.</summary>
    public static readonly MarkDefinition AlterationLevel = new(
        "Gordium: Alteration level", new("5933e452-249d-4df0-b45d-5c0b0dc6cc21"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.alteration_level",
        "For work on an existing building: the alteration level the work is classified, one of: " + AlterationLevelWords.Table.Listed + ". Level 1: removing and replacing or covering existing materials, elements, equipment or fixtures with new ones for the same purpose (602). Level 2: adding or eliminating a door or window, reconfiguring or extending a system, or installing additional equipment, where the work area is 50 percent of the building area or less (603.1). Level 3: where the work area exceeds 50 percent of the building area (604). " +
        "Read only under the work area method (Gordium: Existing building method = Work area, EBCNYS 301.3.2): under another method, or none, it isn't read, and Gordium's Project details says to clear it. " +
        "It decides which chapters' person's checks show (Chapter 8's at Level 2 and 3); where the rooms marked Gordium: Work area contradict it (any room marked with Level 1, a work area being reconfigured space; over half the floor area drawn with Level 2; half or less with Level 3), the level isn't read. Blank: every chapter's show.");

    /// <summary>Whether the work is or includes a change of occupancy (<c>building.change_of_occupancy</c>, EBCNYS 202,
    /// 605).</summary>
    public static readonly MarkDefinition ChangeOfOccupancy = new(
        "Gordium: Change of occupancy", new("dadab7e3-2136-4a80-b9f7-6de81693476b"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.change_of_occupancy",
        "For work on an existing building: Yes when the work is or includes a change of occupancy (EBCNYS 202, 605): a change in the occupancy classification, a change in the purpose of or the level of activity within the building, or a change of use, where the current Building Code requires a greater degree of safety, accessibility, structural strength, fire protection, means of egress, ventilation or sanitation than the building has. No when it doesn't. Blank: the checks a change of occupancy brings show. " +
        "A house checked under the Residential Code: Yes when the work changes the house's use so that other requirements of that code apply (RCNYS R202 CHANGE OF OCCUPANCY), a one-family house made two-family among them. Appendix BO's BO107 then holds the whole house to the code for new construction except where it relaxes it: Gordium checks every room's ceiling height against 6 ft 8 in (BO107.2.3), and an existing escape window's or existing stair's fail that BO107.2.1 or BO107.2.2 may spare needs review instead (never a pass); a person checks the fire separation between the units (R302.3). No: those checks don't apply. Blank, for a house stated existing building work: the ceiling row needs review and asks this.");

    /// <summary>Whether the work area includes exits or corridors more than one tenant shares
    /// (<c>building.shared_exits_or_corridors</c>, EBCNYS 804.1).</summary>
    public static readonly MarkDefinition SharedExitsOrCorridors = new(
        "Gordium: Shared exits or corridors", new("d42e928f-e35a-42af-bc4c-d113a87a7b56"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.shared_exits_or_corridors",
        "For work on an existing building: Yes when the work area includes exits or corridors shared by more than one tenant (EBCNYS 804.1: Section 804's means of egress requirements then apply to a Level 2 alteration). No when it doesn't. Blank: Section 804's checks show.");

    /// <summary>The building's occupancy groups before a change of occupancy (BCNYS Chapter 3), comma separated
    /// (<c>building.previous_occupancy_groups</c>, EBCNYS Table 1011.5).</summary>
    public static readonly MarkDefinition PreviousOccupancyGroups = new(
        "Gordium: Previous occupancy groups", new("246abfb5-c745-40ea-b896-2ccd76776d11"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.previous_occupancy_groups",
        "For a change of occupancy: every occupancy group the building had before the work, the parts not changing included, as the 2025 Building Code of New York State classifies them (Chapter 3), separated by commas: " +
        OccupancyGroupWords.Listed + ". With Gordium: Occupancy groups (after the work), EBCNYS Table 1011.5's hazard categories say whether the change goes to a higher hazard (1011.5.1: the means of egress meet the Building Code) or an equal or lower one (1011.5.2: existing elements meet 905, new ones the Building Code). Blank: the Building Code's means of egress rows need review.");

    /// <summary>The occupancy group a room had before a change of occupancy (<c>rooms[].previous_occupancy_group</c>,
    /// EBCNYS Table 1011.5): set on the rooms whose use changes, so the part of a building that changes lifts on its
    /// own.</summary>
    public static readonly MarkDefinition PreviousOccupancyGroup = new(
        "Gordium: Previous occupancy group", new("869a0589-d8c6-4d9a-af65-6869e645f31c"), MarkValueKind.Text, MarkBinding.Instance,
        [Rooms], "rooms[].previous_occupancy_group",
        "For a change of occupancy of part of a building: on each room whose use changes, the occupancy group it had before the work, one of: " +
        OccupancyGroupWords.Listed + ". With Gordium: Occupancy groups (after the work), EBCNYS Table 1011.5 says which way that part changes, and the Building Code's means of egress rows of those rooms, the doors between them and stories wholly of them stand where Chapter 10 makes the Building Code the law. Leave it blank on rooms whose use doesn't change.");

    /// <summary>Whether a room is in the work area (<c>rooms[].in_work_area</c>, EBCNYS 202 WORK AREA: the reconfigured
    /// spaces as the construction documents show them; for a house, RCNYS BO103.1 WORK AREA: any alteration work).</summary>
    public static readonly MarkDefinition WorkArea = new(
        "Gordium: Work area", new("60ce0c5a-e111-4ad4-b309-94a62f96161c"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Rooms], "rooms[].in_work_area",
        "For work on an existing building: Yes when this room is in the work area, a space reconfigured as the construction documents show (EBCNYS 202). For a house, Yes when any alteration work is done in this room, a stair standing in it or rising from it included (Appendix BO, BO103.1). A room of an addition is new construction, not alteration work: mark it Gordium: Addition, and leave this blank or No. No when it isn't. Gordium measures the work area's share of the floor area drawn against the stated alteration level; for a house, it checks the ceiling height of each room marked Yes, and an existing bedroom's missing escape window on a story whose rooms are all marked No needs review, not a fail. Blank: not known.");

    /// <summary>Whether a room is in an addition to an existing house (<c>rooms[].in_addition</c>, RCNYS R202 ADDITION; an
    /// addition is new construction, BO106.1): the rear addition (docs/decisions/2026-12-01_rear_addition.md).</summary>
    public static readonly MarkDefinition Addition = new(
        "Gordium: Addition", new("2bedb113-5f32-4aa7-b5da-32737dfc39ef"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Rooms], "rooms[].in_addition",
        "For work on an existing house: Yes when this room is floor area an addition makes (RCNYS R202 ADDITION: \"An extension or increase in floor area, number of stories or height of a building or structure.\"), everything in it built new. An addition is new construction (Appendix BO, BO106.1): Gordium holds each room marked Yes to R313.1's ceiling heights (7 ft for habitable space and hallways), and a stair whose rooms are all marked Yes, under it, at its foot and head and over it, is a new stair, whose passes stand where Gordium: Project work states existing building work (blank, they need review until it is stated). No for a room of the existing house, and for one that keeps any part of it: an existing stair, steps or landing the addition encloses, or an attic made habitable under its existing roof (mark that one Gordium: Work area). Where any room is marked, mark every room Yes or No. Blank: not known.");

    /// <summary>Whether a window is an existing window being replaced (<c>openings[].replacement</c>, RCNYS BO102.6: "Where
    /// an existing window, including the sash and glazed portion ... is replaced"): window replacement
    /// (docs/decisions/2026-12-01_window_replacement.md). Revit's phases would show it; they aren't read yet.</summary>
    public static readonly MarkDefinition ReplacementWindow = new(
        "Gordium: Replacement window", new("4a29ae58-8908-4db3-b0f1-6b50dbfff0bc"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Windows], "openings[].replacement",
        "For work on an existing house: Yes when this window replaces an existing window, its sash and glazed portion (RCNYS BO102.6). Where Gordium: Project work states existing building work, a replaced escape window that falls short of R319 needs review instead of failing: R319.5 exempts it from R319.2 if it is the maker's largest standard size that fits the existing frame or rough opening and isn't part of a change of occupancy, BO105.2.3 spares one that conforms to the code in effect when the house was built, and BO105.2.2 allows minor reductions from different materials (a person checks which holds; never a pass). Its window fall protection (R321.2.1) is checked, as BO102.6.3 asks. No for a new window, and for an existing one the work leaves in place: unless its room is marked Gordium: Addition, its fall protection fail then needs review (a person checks whether the work replaces or newly builds it, or it was installed against the code of its day: Appendix BO asks fall protection of a replaced or newly built window, not of an existing one lawfully installed). Blank: read as No.");

    /// <summary>Whether the house is, or the work makes it, a bed and breakfast dwelling (<c>building.bed_and_breakfast</c>,
    /// RCNYS R202 BED AND BREAKFAST DWELLING; Appendix BO's Section BO108): window replacement
    /// (docs/decisions/2026-12-01_window_replacement.md). A classification of the house, never a fact that meets a
    /// requirement.</summary>
    public static readonly MarkDefinition BedAndBreakfast = new(
        "Gordium: Bed and breakfast", new("d521d2c8-16cb-4aa8-91d1-1b5bb65019d4"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.bed_and_breakfast",
        "For work on an existing house: Yes when the house is, or the work makes it, a bed and breakfast dwelling (RCNYS R202: \"An owner-occupied residence resulting from a conversion of a one-family dwelling, used for providing overnight accommodations and a morning meal to not more than ten transient lodgers, and containing not more than five bedrooms for such lodgers.\"). Appendix BO then asks more of its guest bedrooms' escape openings (BO108.4): Gordium holds each escape window's sill row (R319.2.3) and each sleeping room's and loft's escape-opening row (R319.1) for a person's check. No when it isn't: those passes stand, resting on this statement. Blank: for a house stated existing building work, those rows need review and ask this. Yes beside Gordium: Project work = New building says two things at once (a bed and breakfast dwelling is a converted one-family house): neither is read. For a bed and breakfast use (Gordium: Use) it also settles which code governs: Yes, the Residential Code as R101.2 item 4 (three stories or fewer above grade plane, with a separate means of egress); No, the Building Code; blank, which code governs needs review.");

    /// <summary>Whether the project is a new building or work on an existing building (<c>building.existing_building_work</c>,
    /// the 2025 Existing Building Code of New York State, 19 NYCRR Part 1227): one of <see cref="ProjectWorkWords"/>.</summary>
    public static readonly MarkDefinition ProjectWork = new(
        "Gordium: Project work", new("362098b3-738f-49c7-8003-cde694e8a6e5"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.existing_building_work",
        "One of: " + ProjectWorkWords.Table.Listed + ". Work on an existing building (an alteration, a change of use, an addition, a repair or a relocation) is governed by the 2025 Existing Building Code of New York State (19 NYCRR Part 1227: their repair, alteration, change of occupancy, addition and relocation comply with it), whose egress limits can be stricter than the Building Code's on some subjects. " +
        "An addition, a renovation or a change of use is existing building work, even where the new part is new construction. " +
        "New building: the Building Code's answers stand. Existing building work: every Building Code pass and fail needs review (a person checks it against the Existing Building Code). Blank: every pass needs review; fails stand. " +
        "A house checked under the Residential Code: its work is governed by the Residential Code's Appendix BO; stated existing building work, the rows Appendix BO can make stricter (stair headroom, landings and risers, a guard the building official may require, a bed and breakfast's escape openings, a loft's ceiling) need review, except a stair whose rooms are all marked Gordium: Addition (new construction) and a bed and breakfast's escape-opening rows (R319.2.3's sill, R319.1's escape opening in a sleeping room or a loft's room) where Gordium: Bed and breakfast is No; blank, they all need review but those escape-opening rows where Gordium: Bed and breakfast is No; stated new, its answers stand.");

    /// <summary>The Existing Building Code's compliance method the applicant selects (<c>building.existing_building_method</c>,
    /// EBCNYS 301.3): one of <see cref="ExistingMethodWords"/>.</summary>
    public static readonly MarkDefinition ExistingBuildingMethod = new(
        "Gordium: Existing building method", new("0afd8b94-6350-4deb-9572-3d0c0e2790ab"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "building.existing_building_method",
        "For work on an existing building: the compliance method the applicant selects, one of: " + ExistingMethodWords.Table.Listed + ". EBCNYS 301.3: an alteration, addition or change of occupancy complies with one of its three methods, as the applicant selects. " +
        "Prescriptive (Chapter 5): the Building Code for new construction. Work area (Chapters 6 to 12): limits by the work's level. Performance (Chapter 13): a scored evaluation. Whatever the method, no Building Code pass or fail stands for work on an existing building yet; the method is named on its line. Blank: the method not stated.");

    /// <summary>Whether the building has an atrium (<c>building.building_has_atrium</c>, BCNYS 1017.3.2.3).</summary>
    public static readonly MarkDefinition Atrium = new(
        "Gordium: Atrium", new("8c3211a5-546b-463e-8d8c-b70fd753c1b6"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "building.building_has_atrium",
        "Yes when the building has an atrium (BCNYS 202 ATRIUM: an opening connecting two or more stories, closed at the top) that a path of egress travel passes through or that areas open to. BCNYS 1017.3.2.3: \"Where the path of egress travel is not at the level of exit discharge from the atrium, that portion of the total permitted exit access travel distance that occurs within the atrium shall be not greater than 200 feet (60 960 mm).\" " +
        "Yes: a travel distance over 200 ft is checked by a person. No: there is none. Blank: the rules that turn on it need review.");

    // ---- the lot facts the worker asks the architect for that no other mark stated (Ithaca's zoning: §325-3B,
    // §325-8B(1), §325-19E, §325-28): sent as the lot facts of the same names (host_core.facts.STATED_FACTS) only when
    // set, so a blank one is not stated and its rows need review; a value Gordium can't read is said, never sent

    /// <summary>Whether R-1a or R-1b land abuts the lot (<c>facts.abuts_r1_district</c>, §325-19E).</summary>
    public static readonly MarkDefinition AbutsR1 = new(
        "Gordium: Abuts R-1 land", new("e03a7668-69f3-4286-b79e-7e2fedd51174"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "facts.abuts_r1_district",
        "For a use other than a one- or two-family dwelling in R-3a or R-3b: Yes when any R-1a or R-1b land touches the lot (even at a corner) or is across a street, alley, creek or other waterway, railroad or other right-of-way from it. " +
        "§325-19E: \"Development in R-3 Districts which abut R-1 Districts.\" (its lot size, height, coverage and yards change). Gordium reads its test (land that directly abuts) the cautious way, across a street included, as a reading to confirm. No: none. Blank: the rules that turn on it need review.");

    /// <summary>Whether the building is a conversion, not new construction (<c>facts.conversion</c>, §325-3B).</summary>
    public static readonly MarkDefinition Conversion = new(
        "Gordium: Conversion", new("b4ae661a-9d9d-4e7b-addf-cb674911fc28"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "facts.conversion",
        "Yes when the building is made by converting an existing building, not new construction. §325-3B: \"CONVERSION — The changing of use or occupancy by alteration, addition or by other reorganization.\" No: new construction. Blank: the rules that turn on it need review.");

    /// <summary>How many primary buildings stand on the lot (<c>facts.primary_buildings</c>, 1 or more).</summary>
    public static readonly MarkDefinition PrimaryBuildings = new(
        "Gordium: Primary buildings", new("99739cee-bd25-46a2-9ed4-f552654d1209"), MarkValueKind.Integer,
        MarkBinding.Instance, [ProjectInformation], "facts.primary_buildings",
        "A count: the primary buildings on the lot, the main one included: each separate building holding a home or another permitted primary use, never a garage, shed or accessory dwelling unit. " +
        "§325-3B: \"PRIMARY STRUCTURE — A single structure (located on a parcel) containing a use permitted in the zoning district in which it is located.\" A whole number, 1 or more. Blank: read from the drawing, and where the drawing allows more than one count the rows it changes need review.");

    /// <summary>Whether every primary building holds the lot's use (<c>facts.primary_buildings_same_use</c>, §325-8B(1)).</summary>
    public static readonly MarkDefinition PrimaryBuildingsSameUse = new(
        "Gordium: Primary buildings same use", new("8c4cda53-f475-42ff-ad64-b7ba1f85979e"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "facts.primary_buildings_same_use",
        "With more than one primary building: Yes when every one holds the use given for the lot (Gordium: Use), so each needs that use's lot area. " +
        "§325-8B(1): \"For minimum lot size requirements stated in Column 6, Area in Square Feet, for all residential use districts, each square-footage requirement applies separately to the initial permitted primary use and to each additional permitted primary use located in a separate building on the property in question (e.g., in R-2b Districts, an area of 3,000 square feet is required for a one family house or a two-family house, and an additional area of 3,000 square feet is required for each additional one-family house or two-family house on the property).\" No: they hold other uses. Blank: the lot size needs review.");

    /// <summary>The home occupation's indoor floor area (<c>facts.home_occupation_area</c>, sq ft, §325-3B).</summary>
    public static readonly MarkDefinition HomeOccupationArea = new(
        "Gordium: Home occupation area", new("78decf20-6a2b-49f3-910c-c09c2e63d90d"), MarkValueKind.Area,
        MarkBinding.Instance, [ProjectInformation], "facts.home_occupation_area",
        AreaWords + " (Manage > Project Units: 300 typed is 300 sq ft in a square-feet project, 300 m² in a square-meters one): with a home occupation planned, the indoor floor area it uses, its accessory structures included, as typed (never rounded). " +
        "§325-3B HOME OCCUPATION (1)(f): \"The occupation occupies no more than 25% of the dwelling unit and no more than a total of 500 indoor square feet, including accessory structures.\" 0 or more. Blank: the rule needs review.");

    /// <summary>The floor area of the dwelling unit the home occupation is in (<c>facts.home_occupation_unit_area</c>).</summary>
    public static readonly MarkDefinition HomeOccupationUnitArea = new(
        "Gordium: Home occupation unit area", new("2b6debca-6222-4c69-a0b0-c6d754ef4f0d"), MarkValueKind.Area,
        MarkBinding.Instance, [ProjectInformation], "facts.home_occupation_unit_area",
        AreaWords + " (Manage > Project Units: 300 typed is 300 sq ft in a square-feet project, 300 m² in a square-meters one): with a home occupation planned, the floor area of the dwelling unit it is in, as typed (never rounded). " +
        "§325-3B HOME OCCUPATION (1)(f): \"The occupation occupies no more than 25% of the dwelling unit and no more than a total of 500 indoor square feet, including accessory structures.\" 0 or more. Blank: the rule needs review.");

    /// <summary>Whether a detached ADU is in an existing accessory building (<c>facts.adu_existing_building</c>).</summary>
    public static readonly MarkDefinition AduExistingBuilding = new(
        "Gordium: ADU in existing building", new("acd7b1f8-d8f1-4001-8a07-362db5e75524"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "facts.adu_existing_building",
        "For a detached accessory dwelling unit: Yes when it is in an accessory building that already exists; No when it is new construction (§325-28C(7)(b) and (c), its size, and (8)(b), its setbacks, differ). " +
        "§325-28C(7)(b)[1]: \"An existing accessory building may be altered or expanded, provided that it does not exceed the size limitations for new construction.\" Blank: the rules that turn on it need review.");

    /// <summary>The bedrooms in the accessory dwelling unit (<c>facts.adu_bedrooms</c>, §325-28C(3)).</summary>
    public static readonly MarkDefinition AduBedrooms = new(
        "Gordium: ADU bedrooms", new("019161da-e9c1-4219-8cfc-01dbd1071761"), MarkValueKind.Integer,
        MarkBinding.Instance, [ProjectInformation], "facts.adu_bedrooms",
        "A count: the bedrooms in the accessory dwelling unit. §325-28C(3): \"An ADU may have a maximum of two bedrooms.\" A whole number, 0 or more. Blank: the rule needs review.");

    /// <summary>The floor area of an attached ADU (<c>facts.adu_floor_area</c>, sq ft, §325-28C(7)(a)).</summary>
    public static readonly MarkDefinition AduFloorArea = new(
        "Gordium: ADU floor area", new("41c8f63d-368d-4ea9-b371-85828b769d6a"), MarkValueKind.Area,
        MarkBinding.Instance, [ProjectInformation], "facts.adu_floor_area",
        AreaWords + " (Manage > Project Units: 300 typed is 300 sq ft in a square-feet project, 300 m² in a square-meters one): for an attached accessory dwelling unit, its floor area, as typed (never rounded). " +
        "§325-28C(7)(a): \"The ADU shall not exceed 40% of the floor area of the primary structure.\" 0 or more. Blank: the rule needs review.");

    /// <summary>The floor area of the main building an attached ADU is in (<c>facts.primary_floor_area</c>).</summary>
    public static readonly MarkDefinition MainBuildingFloorArea = new(
        "Gordium: Main building floor area", new("f237131b-5e7e-4c8e-94df-a8538de16954"), MarkValueKind.Area,
        MarkBinding.Instance, [ProjectInformation], "facts.primary_floor_area",
        AreaWords + " (Manage > Project Units: 300 typed is 300 sq ft in a square-feet project, 300 m² in a square-meters one): for an attached accessory dwelling unit, the floor area of the whole main building it is in, the ADU included, as typed (never rounded). " +
        "§325-28C(7)(a): \"The ADU shall not exceed 40% of the floor area of the primary structure.\" (whether the 40% is of the whole structure or of the rest of it is an open question, so a close result needs review). 0 or more. Blank: the rule needs review.");

    // ---- the dwelling's own facts which New York code needs (code_scope.py) and Ithaca's zoning reads too: sent as
    // the lot facts of the same names (host_core.facts.STATED_FACTS), each only when set (unset is not stated)

    /// <summary>The dwelling units on this lot (<c>facts.dwelling_units</c>), 1 or more.</summary>
    public static readonly MarkDefinition DwellingUnits = new(
        "Gordium: Dwelling units", new("aa32131a-e757-47a3-abf8-9deb81d7a09a"), MarkValueKind.Integer, MarkBinding.Instance,
        [ProjectInformation], "facts.dwelling_units",
        "A count: the dwelling units on this lot (a building split along its party walls onto several lots: this lot's units only), an accessory dwelling unit not counted (Gordium: Accessory dwelling unit says it). A whole number, 1 or more. Blank: the use's own count (one for a detached one-family dwelling).");

    /// <summary>The dwelling units in the whole attached building, every lot it stands on (<c>facts.attached_units_in_building</c>).</summary>
    public static readonly MarkDefinition UnitsInAttachedBuilding = new(
        "Gordium: Units in the attached building", new("bccb088a-c087-475f-9ff9-53fd10133d0e"), MarkValueKind.Integer,
        MarkBinding.Instance, [ProjectInformation], "facts.attached_units_in_building",
        "A count: for an attached one-family dwelling (one_family_attached): the dwelling units in the whole attached building, every lot it stands on (§325-3B: three to six), 1 or more. It decides whether the building is a townhouse (RCNYS R202: three or more townhouse units). Blank: which code governs needs review.");

    /// <summary>Whether a home occupation is planned (<c>facts.home_occupation</c>).</summary>
    public static readonly MarkDefinition HomeOccupation = new(
        "Gordium: Home occupation", new("c6a7cf3a-28b8-4c18-98f2-cf34215901bf"), MarkValueKind.YesNo, MarkBinding.Instance,
        [ProjectInformation], "facts.home_occupation",
        "Yes when a home occupation is planned (§325-3B: a business, studio or office run by a resident in the dwelling unit); then which code governs needs a person's check (a live/work unit, BCNYS 508.5). No: none. Blank: Gordium assumes none and says so.");

    /// <summary>The rooms let for profit (<c>facts.rooms_let_for_profit</c>), 0 or more.</summary>
    public static readonly MarkDefinition RoomsLetForProfit = new(
        "Gordium: Rooms let for profit", new("2f038e8d-2d26-4e46-b92a-1c51d08bca87"), MarkValueKind.Integer,
        MarkBinding.Instance, [ProjectInformation], "facts.rooms_let_for_profit",
        "A count: the rooms let for profit (to roomers) in the building, 0 or more; with any, the Residential Code covers it only when owner-occupied with five or fewer guestrooms and a sprinkler system (RCNYS R101.2 item 6). Blank: Gordium assumes none and says so.");

    /// <summary>Whether an accessory dwelling unit is on the lot (<c>facts.accessory_dwelling_unit</c>).</summary>
    public static readonly MarkDefinition AccessoryDwellingUnit = new(
        "Gordium: Accessory dwelling unit", new("6fcbf10d-a1c2-406a-b6c7-e726b4a695f2"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "facts.accessory_dwelling_unit",
        "Yes when an accessory dwelling unit (§325-3B, §325-28) is on the lot, attached or detached; then say whether it is detached (Gordium: ADU detached). No: none. Blank: Gordium assumes none and says so.");

    /// <summary>The accessory dwelling units on the parcel (<c>facts.adus_on_parcel</c>), 1 or more.</summary>
    public static readonly MarkDefinition AdusOnParcel = new(
        "Gordium: ADUs on parcel", new("1fa82254-92d5-4f27-acef-924bfc047d7c"), MarkValueKind.Integer, MarkBinding.Instance,
        [ProjectInformation], "facts.adus_on_parcel",
        "A count: with an accessory dwelling unit on the lot, the accessory dwelling units on the parcel, any already there included (§325-28C(1): one per parcel), 1 or more. More than one keeps which code governs at needs review (each may be one more of the building's units, RCNYS R202 DWELLING). Blank: Gordium assumes one, the one stated, and says so.");

    /// <summary>Whether the accessory dwelling unit is detached (<c>facts.adu_detached</c>).</summary>
    public static readonly MarkDefinition AduDetached = new(
        "Gordium: ADU detached", new("ebd07d28-ce47-4e7d-95e7-6e164d7d7bc8"), MarkValueKind.YesNo, MarkBinding.Instance,
        [ProjectInformation], "facts.adu_detached",
        "Yes when the accessory dwelling unit is in its own building; No when it is in or on the main building, where it is one more of the building's dwelling units (RCNYS R202 DWELLING: one or two). Blank, with an ADU on the lot: which code governs needs review.");

    // ---- the house's own facts Ithaca's zoning reads and no drawing shows (UI design change 20): sent as the lot facts
    // of the same names (host_core.facts.STATED_FACTS), each only when set, so an unset one is not stated and its rows
    // need review (never No or 0); a value Gordium can't read is said, never sent, and its rows need review

    /// <summary>Whether a stream or inlet is within 20 ft of the lot (<c>facts.stream_near_lot</c>, §325-26).</summary>
    public static readonly MarkDefinition StreamNearLot = new(
        "Gordium: Stream within 20 ft", new("17620cff-9a18-449f-900b-cd66e0ed1b82"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "facts.stream_near_lot",
        "Yes when any inlet wall, or the bank of an inlet channel or stream (at average water level), is within 20 ft of the lot; then give the distance (Gordium: Distance from stream). " +
        "§325-26: \"No new structure shall be located nearer than 20 feet to an inlet wall or to the bank of an inlet channel or stream, measured at an average water level, except for those structures directly connected with marine or public or commercial recreation activities.\" No: none. Blank: the rule needs review.");

    /// <summary>The least distance from a new structure to that wall or bank (<c>facts.stream_distance</c>, feet).</summary>
    public static readonly MarkDefinition StreamDistance = new(
        "Gordium: Distance from stream", new("6b203698-192c-4814-b27c-4e5968fa8111"), MarkValueKind.Length,
        MarkBinding.Instance, [ProjectInformation], "facts.stream_distance",
        "A length, in this project's length units (Manage > Project Units: 3 typed is 3 ft in a feet project, 3 mm in a millimeter one): with a stream or inlet within 20 ft of the lot, the least horizontal distance from any new structure (house, addition, garage, deck, fence; not a patio or terrace) to the inlet wall or the stream's bank, at average water level, as typed (never rounded). " +
        "§325-26: \"No new structure shall be located nearer than 20 feet to an inlet wall or to the bank of an inlet channel or stream, measured at an average water level, except for those structures directly connected with marine or public or commercial recreation activities.\" §325-3B: \"Structures shall not include patios or terraces.\" 0 or more. Blank: the rule needs review.");

    /// <summary>The most people in any one dwelling unit not related to its family (<c>facts.unrelated_persons</c>).</summary>
    public static readonly MarkDefinition UnrelatedPersons = new(
        "Gordium: Unrelated people per unit", new("74a581ac-f1c6-4062-a97f-0504955d2175"), MarkValueKind.Integer,
        MarkBinding.Instance, [ProjectInformation], "facts.unrelated_persons",
        "A count: the most people in any one dwelling unit not related by blood, marriage or adoption to its household's family, minor dependent children in a parent's or relative's care left out. " +
        "§325-3B DWELLING, ONE-FAMILY: \"A dwelling unit occupied exclusively for residential purposes by an individual or family and not more than one unrelated individual or a functional family unit. In the R-1 Zones, occupancy by an individual or a family and not more than two unrelated individuals is permitted if the dwelling is owner-occupied.\" " +
        "A whole number, 0 or more. Blank: the occupancy rule needs review.");

    /// <summary>Whether the owner lives in the one-family dwelling itself (<c>facts.owner_occupied</c>).</summary>
    public static readonly MarkDefinition OwnerOccupied = new(
        "Gordium: Owner-occupied", new("489c2902-38ec-430f-aa5e-47675cb48eff"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "facts.owner_occupied",
        "Yes when the dwelling is owner-occupied: its owner, exactly as §325-3B defines OWNER below (who holds the property, and how, both count), maintains his or her principal residence in it. " +
        "With an accessory dwelling unit on the lot, whether an owner living only in the ADU counts is an open question: a person checks it. " +
        "§325-3B: \"In the R-1 Zones, occupancy by an individual or a family and not more than two unrelated individuals is permitted if the dwelling is owner-occupied.\" " +
        "OWNER (§325-3B, where owner-occupancy is required): \"A person who maintains his/her principal residence in property for more than six months of each calendar year and who is: (1) The sole owner of record of the property, as reflected in a deed recorded in the Tompkins County Clerk's Office; (2) A tenant by the entirety or joint tenant with right of survivorship, as reflected in a deed recorded in the Tompkins County Clerk's Office; or (3) A tenant in common of at least a 50% interest in the property, as reflected in a deed recorded in the Tompkins County Clerk's Office, provided that such interest was acquired: (a) For full market value, paid to the grantor; or (b) By descent or devise following the death of the former owner.\" " +
        "No: not owner-occupied. Blank: the occupancy rule needs review where it matters.");

    /// <summary>Whether the household is to be shown to the City to be a functional family unit (<c>facts.functional_family_unit</c>).</summary>
    public static readonly MarkDefinition FunctionalFamilyUnit = new(
        "Gordium: Functional family unit", new("868efeab-7254-4c46-bf04-564a4c853946"), MarkValueKind.YesNo,
        MarkBinding.Instance, [ProjectInformation], "facts.functional_family_unit",
        "Yes when the household is to be shown to the City to be a functional family unit (the City's finding: Gordium then says a person checks it). " +
        "§325-3B FUNCTIONAL FAMILY UNIT: \"A group of individuals living together in a single dwelling unit and functioning as a family with respect to those characteristics that are consistent with the purposes of zoning restrictions in residential neighborhoods. (1) In determining whether or not a group of unrelated individuals is a functional family unit under the definition set forth above, the following criteria must be present: (a) The occupants must share the entire dwelling unit. A unit in which the various occupants act as separate roomers cannot be deemed to be occupied by a functional family unit. (b) The household must have stability with respect to the purpose of this chapter. Evidence of such stability may include the following: [1] The presence of minor dependent children regularly residing in the household. [2] Proof of the sharing of expenses for food, rent or ownership costs, utilities and other household expenses and sharing in the preparation, storage and consumption of food. [3] Whether or not different members of the household have the same address for the purposes of: [a] Voter registration. [b] Drivers' licenses. [c] Motor vehicle registration. [d] Summer or other residences. [e] The filing of taxes. [4] Common ownership of furniture and appliances among the members of the household. [5] Enrollment of dependent children in local schools. [6] Employment of householders in the local area. [7] A showing that the household has been living together as a unit for a year or more, whether in the current dwelling unit or other dwelling units. [8] Any other factor reasonably related to whether or not the group or persons is the functional equivalent of a family. (2) A group of individuals living in the same dwelling unit shall be presumed not to be a functional family unit, as defined in this section, if such dwelling unit contains four or more college students over the age of 16 years. (a) A college student is a person who attends, at least half time, any college, university or other institution authorized to confer degrees by the State of New York. (b) For the purpose of this presumption, minor dependent children of any other member of the household shall be excluded in calculating the number of college students in the household. (3) A group of individuals living together in the same dwelling unit shall be presumed not to be a functional family unit, as defined in this section, if the dwelling unit is occupied by four or more unrelated adults over the age of 18 years and is not occupied by minor dependent children. (4) The presumptions set forth in Subsections (2) and (3) of this definition may be rebutted by sufficient evidence of the characteristics set forth in Subsection (1) of this definition.\" " +
        "No: not one. Blank: the occupancy rule needs review where it matters.");

    /// <summary>The cars all the lot's private garages hold together (<c>facts.garage_cars</c>).</summary>
    public static readonly MarkDefinition GarageCars = new(
        "Gordium: Garage cars", new("08e37847-735e-417a-85fa-fb945a28276f"), MarkValueKind.Integer,
        MarkBinding.Instance, [ProjectInformation], "facts.garage_cars",
        "A count: the cars the lot's private garages hold, all together: every private garage as §325-3B defines it below, attached or detached; 0 if there is none (a carport isn't enclosed). " +
        "Zoning chart, Private garage, note 6: \"For not more than three cars.\" §325-3B GARAGE, PRIVATE: \"An enclosed space for the storage of one or more motor vehicles, provided that no business, occupation or service is conducted for profit therein.\" " +
        "A whole number, 0 or more. Blank: the garage rule needs review.");

    /// <summary>The private garages on the lot (<c>facts.private_garages</c>), asked only once the cars are over three.</summary>
    public static readonly MarkDefinition PrivateGarages = new(
        "Gordium: Private garages", new("92d7674d-e182-407c-a43b-2acb0146265b"), MarkValueKind.Integer,
        MarkBinding.Instance, [ProjectInformation], "facts.private_garages",
        "A count: with more than three garage cars, the private garages on the lot, an attached garage counted. " +
        "Zoning chart, Private garage, note 6: \"For not more than three cars.\" Whether that limits each garage or all of them together is an open question, so cars spread over garages of three or fewer each need a person's check. A whole number, 1 or more. Blank: the garage rule needs review when the cars are over three.");

    /// <summary>The <see cref="GroundFrom"/> words and the <c>grade_from</c> each sends.</summary>
    public static IReadOnlyList<(string Word, string GradeFrom)> GroundWords => [("Spot grades", "spot"), ("Finished spot grades", "finished_spots")];
    /// <summary>A level the architect says has no rooms at all (a roof, a turret's top: Revit finds enclosed areas
    /// there between walls and parapets). Yes: its enclosed areas with no Room aren't sent as spaces whose use isn't
    /// known; a Room drawn on it disagrees, and is listed first as a conflict (the tick then doesn't count). Blank or
    /// No: its enclosed areas with no Room are each sent so, and every sleeping-room rule needs review.</summary>
    public static readonly MarkDefinition NoRoomsOnLevel = new(
        "Gordium: No rooms on this level", new("c8cc09e8-00ce-4e4b-a27a-4c2d23410a02"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Levels], "unknown_spaces (an enclosed area with no Room on a level ticked Yes isn't one) and all_levels[].no_rooms",
        "Yes for a level with no rooms at all (a roof, the top of a turret). Its enclosed areas with no Room are then not treated as rooms nobody drew; a Room drawn on it is listed as a conflict. Blank or No: each enclosed area with no Room on it keeps every sleeping-room rule needing review.");

    /// <summary>A level the architect says is no story (<c>all_levels[].not_a_story</c>): a reference or datum level, a
    /// roof level. The Building Code's story places (model_measurement/routes/story_place.py) then never try it as a
    /// story nobody drew rooms on, so a datum under a slab no longer unsettles which story is the first above grade
    /// plane. Yes only: blank or No, the level is tried both ways as before. Rooms, or an enclosed area with no Room,
    /// on a level ticked Yes disagree with it, and no story is placed.</summary>
    public static readonly MarkDefinition NotAStory = new(
        "Gordium: Not a story", new("0938c91d-d646-49f7-b072-465fecbb9325"), MarkValueKind.YesNo, MarkBinding.Instance,
        [Levels], "all_levels[].not_a_story",
        "Yes for a level that is no story of the building: a reference or datum level (top of foundation, a sill height), or a roof level. " +
        "Gordium then never counts it as a story nobody drew rooms on when it works out which story is the first, second or fourth above grade plane (BCNYS Tables 1006.3.4(1) and (2)). " +
        "Blank or No: such a level with no rooms is tried both as a story and not, and the stories' places it could change need review. Rooms, or an enclosed area with no Room, on a level ticked Yes disagree with it: no story's place is measured (for a roof whose walls close off an area, tick Gordium: No rooms on this level too).");

    // ---- step 6: what the house has none of (design note, sections 2 and 4; HasNone) ------------------------------
    // One Yes/No on Project Information per kind: the three kinds the description lists itself (an empty list says
    // none) and every kind of the format's has_none (model_measurement.interior.has_none.KINDS). Yes is sent only when
    // nothing of that kind is drawn and nothing could hide one; No or unset: not stated, that kind not read.

    /// <summary>What every "has none" tick's name starts with, as Revit shows it (the name is bound once; GOD-164 keeps
    /// it, Option A).</summary>
    public const string NoneTickPrefix = "Gordium: This house has no ";

    /// <summary>A mark named in words: a "has none" tick in double quotes, as the name Revit shows (the architect finds
    /// it in Properties), so its "house" never reads as Gordium calling the building one and SetupWords.InBuildingWords
    /// never rewords it (GOD-164); every other mark as it is.</summary>
    public static string Said(MarkDefinition m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return m.Name.StartsWith(NoneTickPrefix, StringComparison.Ordinal) ? $"\"{m.Name}\"" : m.Name;
    }

    private static MarkDefinition NoneTick(string name, string guid, string feeds, string what, string? more = null) => new(
        "Gordium: This house has no " + name, new(guid), MarkValueKind.YesNo, MarkBinding.Instance, [ProjectInformation], feeds,
        $"Yes when the house has no {what} at all (however drawn). Sent only when nothing of the kind is drawn and nothing " +
        "could hide one. " + (more is null ? "" : more + " ") + "Blank or No: not stated, so its egress rules need review.");

    public static readonly MarkDefinition NoStairs = NoneTick("stairs", "a1f4e4bd-612e-4ac3-8f40-29734e304311", "stairs: []", "stairs");
    public static readonly MarkDefinition NoDoors = NoneTick("doors", "06f6906a-a8b1-4ca9-81bc-f073346c5bad", "doors: []", "doors");
    public static readonly MarkDefinition NoGuards = NoneTick("guards", "8ba873c3-cea1-4adc-b301-52e61ba9c1a4", "guards: []",
                                                               "guards (at a floor's edge or along a stair)");
    public static readonly MarkDefinition NoBasements = NoneTick("basements", "a96ef278-0a0e-4787-b2ed-0f5e3fd4e693",
                                                                  "has_none: basement", "basement");
    public static readonly MarkDefinition NoHabitableAttics = NoneTick("habitable attics", "bccc5c23-d42d-47cf-bd62-0c45311db280",
                                                                        "has_none: habitable_attic", "habitable attic");
    public static readonly MarkDefinition NoSleepingLofts = NoneTick("sleeping lofts", "348c128f-c23b-40af-a0ea-2b1acaa45d46",
                                                                      "has_none: sleeping_loft", "sleeping loft");
    // the where-provided features (2026-12-01): the same tick answers the Building Code's ramp rules (1012) for any building
    public static readonly MarkDefinition NoRamps = NoneTick("ramps", "6aad2ebe-4051-49b2-bae3-e531d9d620f4", "has_none: ramp", "ramp, inside or out",
        "A ramp is any walking surface steeper than 1 in 20 (RCNYS R202 and BCNYS 202 RAMP): an entrance ramp, a sloped walk on the site, and a parking garage's vehicle ramp that people walk on to get out (BCNYS 1012.1 exception 3) included. " +
        "For a building the Building Code covers, Yes also sets aside its ramp checks (1012) as not applicable, resting on your statement (never a pass); a ramp the model draws beside the tick isn't a ramp-free building, and those checks say so.");
    public static readonly MarkDefinition NoAlternatingTreadDevices = NoneTick(
        "alternating tread devices", "3e807c15-9890-4ed0-9f16-98ee891af0f1", "has_none: alternating_tread_device",
        "alternating tread device");
    // no apostrophe in a parameter's name: "ship ladders" (the format's "ship's ladders")
    public static readonly MarkDefinition NoShipLadders = NoneTick("ship ladders", "0249580f-f83a-431e-9e59-9e9e5a542066",
                                                                    "has_none: ships_ladder", "ship's ladder");
    public static readonly MarkDefinition NoPatioCovers = NoneTick("patio covers", "0b28269f-ee8a-4939-b3ed-2ac97d6b44d1",
                                                                    "has_none: patio_cover", "patio cover");
    public static readonly MarkDefinition NoProjectionOverEscapeOpening = NoneTick(
        "deck or porch or cantilever over an escape opening", "820cd2d1-5b6d-416d-afa8-01cb1f0c4515",
        "has_none: deck_porch_or_cantilever_over_escape_opening", "deck, porch or cantilever over any escape opening");
    public const string Floors = "OST_Floors";

    /// <summary>What a site slab is (reading design note, section 1, "Site slabs"): on a Floor under none of the
    /// house's walls or roofs, which Revit can't tell from a porch. Read only on such a floor (<see cref="SiteSlabs"/>);
    /// unset, the rows it could change need review.</summary>
    public static readonly MarkDefinition SiteSlab = new(
        "Gordium: Site slab is", new("56113427-6ae6-430d-95dd-2472fbefff71"), MarkValueKind.Text, MarkBinding.Instance,
        [Floors], "buildings (a porch...) or left_out[].slab",
        "For a floor outside the house (under none of its walls or roofs), what it is, one of: " +
        string.Join(", ", SlabKinds.Words) + ". A porch, deck, landing or ramp counts in lot coverage and the yards; " +
        "a patio, terrace or walk (less than 18 in above grade, no roof) and parking or a driveway don't count in lot " +
        "coverage. Blank: lot coverage and the yards need review.");

    public const string GenericModels = "OST_GenericModel";
    public const string StairsCategory = "OST_Stairs";

    /// <summary>The categories a structure standing apart from the house is drawn in when it isn't drawn as the building
    /// (a freestanding deck, a landing, a shed drawn as a Generic Model, a family or an in-place family): what
    /// <see cref="SiteObject"/> is bound to. Every one is a model category that takes bound parameters in Revit 2025 to
    /// 2027 (to check on the trial: "Mark for egress" binds them). An element of another category standing apart keeps
    /// the yards needing review, unmarked (it can't be cleared); Planting and Entourage need no mark
    /// (<see cref="SiteReader.NotStructures"/>).</summary>
    public static readonly IReadOnlyList<string> SiteObjectCategories =
    [
        GenericModels, "OST_SpecialityEquipment", "OST_Site", "OST_Mass", "OST_Furniture", "OST_Casework",
        "OST_StructuralFraming", "OST_StructuralFoundation", "OST_Parking",
        // review round 1: an AC condenser or a site light standing apart holds every yard; the architect can clear it
        "OST_MechanicalEquipment", "OST_LightingFixtures",
    ];

    /// <summary>An element the architect says is not a stair, a stair's part or a guard (Ben, 2026-11-20, Q2: a real
    /// model's wall niches, corbels and trim drawn as Generic Models; Pacific Continental has 19). Yes: that element no
    /// longer stops the stairs (and guards) being read, and each one cleared is listed in the marking list and the Read
    /// inside log. Bound to every category whose other elements could be a stair (Generic Models, Stairs, Railings),
    /// but it never clears a Revit Stair, Railing or multistory stair: Yes on one is a conflict, listed first, and the
    /// element is read as what it is. Blank or No: not stated, so it still stops the stairs being read.</summary>
    public static readonly MarkDefinition NotAStair = new(
        "Gordium: Not a stair", new("6f527562-6b18-467b-9e86-5a2c5489dbc2"), MarkValueKind.YesNo, MarkBinding.Instance,
        [GenericModels, StairsCategory, Railings], "stairs and guards (a cleared element doesn't stop them being read)",
        "Yes for a generic model or family that is not a stair, a stair's part or a guard (a wall niche, a corbel, trim): " +
        "it then doesn't stop the stairs being read, and is listed as cleared by you. Never clears a Revit Stair or Railing. " +
        "Blank or No: it could be a stair drawn another way, so no stair is read for egress.");

    /// <summary>What an object on the lot that isn't the building is (reading design note, section 1, "Objects standing
    /// apart"): a freestanding deck, porch, landing or ramp drawn as a Generic Model or a family is "part of the
    /// building in both the determination of required yards and lot coverage" (§325-18A), and no other building or
    /// structure may occupy a yard (§325-3B YARD), so one standing apart from the house keeps the yards needing review
    /// until it says what it is. Its words (<see cref="SiteObjectKinds"/>): a porch, deck, landing or ramp, or a garage,
    /// shed or carport (an accessory building, §325-25), each measured as a building; or "Not a structure" (STRUCTURE:
    /// "Anything constructed or erected on the ground"; a bench, a sculpture set on the lawn). Never the slab words
    /// (review round 1): a patio or a driveway leaves every check, so those are read on Floors only (site slabs), where
    /// the shape is a slab; a garage drawn as a Generic Model and marked "Parking" must never vanish from the
    /// check.</summary>
    public static readonly MarkDefinition SiteObject = new(
        "Gordium: Site object is", new("2f1ba96f-363b-4bdb-a03c-832fad615857"), MarkValueKind.Text, MarkBinding.Instance,
        SiteObjectCategories, "buildings (a porch, a garage...) or left_out[].could_be_building",
        "For a generic model or family on the lot that isn't part of the house's walls, floors or roof, what it is, one of: " +
        SiteObjectKinds.Listed + ". A porch, deck, landing or ramp, or a garage, shed or carport, is measured as a " +
        "building (lot coverage and the yards); not a structure keeps no yard waiting. A patio, walk or driveway is a " +
        "floor's word (Gordium: Site slab is), not read here. Blank: one standing apart from the house keeps the yards " +
        "needing review.");

    /// <summary>The check sets the team chose to see first (docs/decisions/2026-11-29_check_sets.md): the words of
    /// <see cref="CheckSetChoice.Words"/>, kept on Project Information so everyone on the project sees the same view.
    /// Never a fact: it is not in <see cref="All"/>, never sent to the checker, and never changes what is checked; the
    /// pane adds it the first time a choice is saved.</summary>
    public static readonly MarkDefinition CheckSets = new(
        "Gordium: Check sets", new("546e4846-6ba7-4e65-9db3-4d009ba8c09e"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "",
        "What Gordium's pane lists first, as chosen in the pane: preset=schematic_design, design_development, construction_documents or all; " +
        "or off= the sets turned off, by key (off=zoning,travel_distance); then names= your firm's names for the phases " +
        "(names=schematic_design:SD,design_development:DD). Gordium still checks every rule: a set turned off is only left out of the list, every " +
        "fail is still shown, and the pane's headline and the printed summary never say complies unless every set is on (a summary of part of " +
        "the check is stamped Partial check; the state at the top of the pane is the whole check's). Blank, or words Gordium can't read: every set is on.");

    /// <summary>The code edition the project is checked under (<see cref="EditionChoice"/>; the architect-experience
    /// redesign, Ben 2026-12-06): blank is the edition Gordium has in force; "earlier:2020" says the permit was applied for
    /// under an earlier edition, which Gordium doesn't cover, so nothing is checked. Never a fact sent to the checker: it
    /// is not in <see cref="All"/>; the pane adds it the first time an edition is changed.</summary>
    public static readonly MarkDefinition CodeEdition = new(
        "Gordium: Code edition", new("0a7cc589-84a2-4dba-a275-e40add971d12"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "",
        "The code edition this project is checked under, as chosen in Gordium's Project details: blank is the edition in force (the " +
        "one Gordium has rulebooks for); earlier:YYYY says the permit was applied for under an earlier edition, which Gordium " +
        "doesn't check yet: then nothing is checked against the wrong edition.");

    /// <summary>The Architect review results the architect ticked "Reviewed" in the pane (Ben, 2026-12-14:
    /// <see cref="HandChecks"/>): one short fingerprint per result, no name and no time, kept on Project Information so it
    /// travels with the file. Never a fact: it is not in <see cref="All"/>, never sent to the checker, never makes a result
    /// pass, and is never printed in the Summary or Excel; the pane adds it the first time a result is ticked.</summary>
    public static readonly MarkDefinition HandChecks = new(
        "Gordium: Hand checks done", new("58d4ea18-1ef0-4083-a2af-b197cc318537"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "",
        "The Architect review results ticked \"Reviewed\" in Gordium's pane, one fingerprint each: the rule, where it " +
        "applies and its words. A result whose rule, place or words change is no longer ticked. Gordium's checker never reads " +
        "it: a tick is the architect's own review, never a pass. Blank: nothing ticked.");

    /// <summary>The use the occupancy groups were last confirmed for in Gordium's Project details (GOD-64:
    /// <see cref="GroupsFollowUse"/>): while the use is another, the groups step asks to confirm them again. Never a fact:
    /// it is not in <see cref="All"/> and never sent to the checker; Save adds it the first time the groups are ticked.</summary>
    public static readonly MarkDefinition GroupsSetForUse = new(
        "Gordium: Groups set for use", new("c6b0d1c4-3f7e-4a52-9b8e-6e1f2a7d9c35"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "",
        "Written by Gordium when you tick the occupancy groups in Gordium's Project details: the use they were ticked for. " +
        "When Gordium: Use changes, Project details asks you to confirm the groups for the new use. Don't type in it.");

    /// <summary>The architect's "Check as stated" on Setup's card where stated facts contradict the occupancy groups
    /// (GOD-264: <see cref="GroupsContradiction"/>): a stamp of who, the day and the checker's fingerprint of exactly what
    /// disagrees, sent as <c>building.groups_confirmed</c>. The checker reads the groups on it only while that fingerprint
    /// matches; any change lapses it. Not in <see cref="All"/>: added to Project Information the first time it is written.</summary>
    public static readonly MarkDefinition GroupsConfirmed = new(
        "Gordium: Groups confirmed as stated", new("75e44af3-417d-4299-a442-9a7cc3d2d809"), MarkValueKind.Text,
        MarkBinding.Instance, [ProjectInformation], "",
        "Written by Gordium from the \"Check as stated\" button in Project details, where other facts you stated disagree " +
        "with the occupancy groups: who confirmed them, when, and what they disagreed with. Gordium then checks by the groups " +
        "as stated. Any change to those facts asks again. Don't type in it.");

    /// <summary>Every mark, in the design note's order.</summary>
    public static readonly IReadOnlyList<MarkDefinition> All =
    [
        SleepingRoom, EscapeOpening, ExitDoor, Operation, ClearWidth, ClearHeight, ClearOffset, ClearSource,
        ClearConfirmed, TopRailIsHandrail, AllStairs, AllGuards, Zone, Use, LotSurveyed, CornerLot, StreetEdge, GroundFrom, SpotGradesFinished,
        NoStairs, NoDoors, NoGuards, NoBasements, NoHabitableAttics, NoSleepingLofts, NoRamps, NoAlternatingTreadDevices,
        NoShipLadders, NoPatioCovers, NoProjectionOverEscapeOpening, NoRoomsOnLevel, NotAStory, NotAStair, SiteSlab, SiteObject,
        CanBeLocked, PassThrough, Exit, Stories, NotOccupied, RoomFunction, RoomUnit,
        FollowsBuildingCode, StoriesAboveGradePlane, SeparateMeansOfEgress, TownhouseUnits, CareFacility, OccupancyGroups,
        SprinklerSystem, AssemblyFixedSeating, SpecialEgressSpaces, MerchandisePads, EgressBalconyIncrease, R2SleepingUnits,
        EscapeOpenings1031, Atrium, OccupiedOutdoorAreas, OccupantLoadIncreased, OtherLevelsReachCorridors,
        AmbulatoryCareFacility, CorridorsWithinDwellingUnits, EmergencyVoiceAlarm, Mezzanines, LoadsNotByArea, HighRiseBuilding, UndergroundBuilding,
        StagesOrPlatforms, AircraftRelatedOccupancy, ServiceCorridors, AssemblySpaces, ManualFireAlarmSystem, SmokeproofEnclosures, StandpipeSystem, ConstructionType, SpecialHeightAreaProvisions, UnwalledCoveredAreas,
        FireRatedGlazing, SpecialFireProtectives, SmokeBarriers, SmokePartitions, ElevatorsOrLifts, AreasOfRefuge, ShaftsOrFloorOpenings, ExitPassageways, HorizontalExits,
        EgressBalconies, ExteriorExitStairways, SmokeControl, SpecialRoomsOrUses, SpecialInteriorFinishes, SpecialDoorHardware, AlternativeSystems, AccessoryOccupancies,
        NfpaThirteenRHeights, DischargeLevelSeparatedBelow, DischargeVestibuleFirePartition, ProjectWork, ExistingBuildingMethod, AlterationLevel, ChangeOfOccupancy, SharedExitsOrCorridors, PreviousOccupancyGroups,
        WorkArea, Addition, ReplacementWindow, BedAndBreakfast, PreviousOccupancyGroup,
        DwellingUnits, UnitsInAttachedBuilding, HomeOccupation, RoomsLetForProfit, AccessoryDwellingUnit,
        AduDetached, AdusOnParcel,
        StreamNearLot, StreamDistance, UnrelatedPersons, OwnerOccupied, FunctionalFamilyUnit, GarageCars, PrivateGarages,
        AbutsR1, Conversion, PrimaryBuildings, PrimaryBuildingsSameUse, HomeOccupationArea, HomeOccupationUnitArea,
        AduExistingBuilding, AduBedrooms, AduFloorArea, MainBuildingFloorArea,
        DoorLeaves, DoorHardware,
        ToposolidFinished, BelowGrade, WellArea, WellWidth, WellProjection, WellDepth, WellLadder, WellLadderWidth, WellRungProjection,
        WellRungSpacing, WellStepTread, WellStepRiser, WellLadderFullHeight, WellLadderEncroachment, WellOtherEncroachment,
        CorridorFireRating, SmokePartitionWalls,
        Address, Place, CodeBooks,
    ];

    /// <summary>What a number typed in a mark means, said before it is typed, true wherever it is read: "count" for a
    /// whole number; "length" for a length, typed in the project's length units in Revit's dialogs and the Setup form
    /// alike (the form's label names the unit: <see cref="LengthUnits"/>); null for a mark that takes no number.</summary>
    public static string? Unit(MarkDefinition m) => m.Kind switch
    {
        MarkValueKind.Length => "length",
        MarkValueKind.Area => "area",
        MarkValueKind.Integer => "count",
        _ => null,
    };

    /// <summary>The words every length mark's tooltip opens with: in Revit's own dialogs a number is read in the
    /// project's length units, so the tooltip never names one unit (review round 2 of change 20: "In feet" was false in
    /// a meters project, where 15 typed is 15 m).</summary>
    public const string LengthWords = "A length, in this project's length units";

    /// <summary>The words every area mark's tooltip opens with: in Revit's own dialogs an area is read in the project's
    /// area units, so the tooltip never names one unit.</summary>
    public const string AreaWords = "An area, in this project's area units";

    // ---- reading a mark: an unset mark is "not stated", never a default (principle 4) -----------------------------

    /// <summary>A Yes/No mark: true or false only when Revit says it has a value (<c>Parameter.HasValue</c>) stored as
    /// 1 or 0; anything else (not on the element, never set, another storage) is null: not stated.</summary>
    public static bool? YesNo(MarkValue? v) =>
        v is { HasValue: true, Integer: 1 } ? true : v is { HasValue: true, Integer: 0 } ? false : null;

    /// <summary>A text mark, trimmed; null when not stated or blank.</summary>
    public static string? Text(MarkValue? v) =>
        v is { HasValue: true, Text: { } t } && !string.IsNullOrWhiteSpace(t) ? t.Trim() : null;

    /// <summary>A whole-number mark (Revit's Integer); null when not stated. Never 0 for blank: an unset Integer
    /// parameter's AsInteger() is 0 with HasValue false.</summary>
    public static int? Count(MarkValue? v) => v is { HasValue: true, Integer: { } n } ? n : null;

    /// <summary>A length mark (feet); null when not stated or not a finite number. Never 0 for blank.</summary>
    public static double? Length(MarkValue? v) =>
        v is { HasValue: true, Number: { } d } && double.IsFinite(d) ? d : null;

    /// <summary>An area mark (square feet, Revit's internal unit); null when not stated or not a finite number. Never 0
    /// for blank.</summary>
    public static double? Area(MarkValue? v) => Length(v);
}

/// <summary>The architect-facing operation list (the <c>Gordium: Operation</c> mark), each word through a fixed table
/// to the interior description's own word: the openings list and the doors list use different words
/// (docs/interior/interior_description_format.md). A word not in the table is not stated, never a near guess.</summary>
public static class Operations
{
    /// <summary>Architect's word → (the opening's word, the door's word or null when it isn't a door's operation).</summary>
    private static readonly (string Word, string Opening, string? Door)[] Table =
    [
        ("Casement", "casement", null),
        ("Double hung", "double_hung", null),
        ("Single hung", "single_hung", null),
        ("Horizontal slider", "horizontal_slider", null),
        ("Awning", "awning", null),
        ("Hopper", "hopper", null),
        ("Pivot", "pivot", null),
        ("Tilt-turn", "tilt_turn", null),
        ("Fixed", "fixed", null),
        ("Side-hinged door", "side_hinged_door", "side_hinged"),
        ("Sliding door", "sliding_door", "sliding"),
        // the openings list has no folding or pocket word: "other", which needs the maker's clear opening
        ("Folding door", "other", "folding"),
        ("Pocket door", "other", "pocket"),
        ("Other", "other", "other"),
    ];

    /// <summary>The words the architect may type, in the list's order.</summary>
    public static IReadOnlyList<string> Words { get; } = Table.Select(t => t.Word).ToList();

    private static int Find(string? word) =>
        word is null ? -1 : Array.FindIndex(Table, t => string.Equals(t.Word, word.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The opening's operation (<c>openings[].operation</c>) for the architect's word, or null.</summary>
    public static string? ForOpening(string? word) => Find(word) is var i and >= 0 ? Table[i].Opening : null;

    /// <summary>The opening's operation for a window (any word in the list) or a door (a door's word only: a window's
    /// word on a door, "Casement", is not stated, never a window's operation, which would read the door as not a
    /// door). The one rule the reader and the marking list both use.</summary>
    public static string? ForOpening(string? word, bool isDoor) =>
        isDoor && ForDoor(word) is null ? null : ForOpening(word);

    /// <summary>The door's operation (<c>doors[].operation</c>), or null (a window's word on a door is not a door's
    /// operation: not stated).</summary>
    public static string? ForDoor(string? word) => Find(word) is var i and >= 0 ? Table[i].Door : null;
}

/// <summary>A fixed table from the architect's word to the interior description's own (trimmed, any case): a word not
/// in it is not stated, never a near guess. The room uses and the exit kinds (escape routes).</summary>
public sealed class WordTable(params (string Word, string Described)[] table)
{
    /// <summary>The words the architect may type, in the list's order.</summary>
    public IReadOnlyList<string> Words { get; } = table.Select(t => t.Word).ToList();

    /// <summary>The words as the architect reads them in a sentence.</summary>
    public string Listed => string.Join(", ", Words);

    /// <summary>The description's word for the architect's, or null.</summary>
    public string? Of(string? word) =>
        word is null ? null
        : Array.FindIndex(table, t => string.Equals(t.Word, word.Trim(), StringComparison.OrdinalIgnoreCase)) is var i and >= 0
            ? table[i].Described : null;

    /// <summary>The architect's word for the description's.</summary>
    public string WordFor(string described) => table.First(t => t.Described == described).Word;
}

/// <summary>A room's use (<c>Gordium: Use</c> on a Room) → <c>rooms[].use</c> (the route code's <c>USES</c>).</summary>
public static class RoomUses
{
    public static WordTable Table { get; } = new(
        ("Corridor", "corridor"), ("Lobby", "lobby"), ("Day care", "day_care"), ("Accessory storage", "accessory_storage"),
        ("Kitchen", "kitchen"), ("Toilet", "toilet"), ("Closet", "closet"), ("Workroom", "workroom"), ("Other", "other"));

    public static IReadOnlyList<string> Words => Table.Words;
}

/// <summary>A room's function (<c>Gordium: Function</c> on a Room) → <c>rooms[].function</c>: BCNYS Table 1004.5's rows
/// in its order (the BCNYS rulebook's records/occupant_load_factors.yaml <c>functions</c>, each with its factor), each
/// in words close to the table's own, then the four words for a room that is outdoors (<see cref="Outdoor"/>: a porch,
/// a balcony, a deck or a terrace drawn as a room, no indoor floor area and no indoor route room:
/// model_measurement/routes/outdoor.py), then Vestibule (a room only a way out behind an exit stair: no occupant load of
/// its own, its door out the stair's: model_measurement/routes/floor.py).</summary>
public static class RoomFunctions
{
    public static WordTable Table { get; } = new(
        ("Accessory storage or mechanical equipment room", "accessory_storage_mechanical"), ("Agricultural building", "agricultural"),
        ("Aircraft hangar", "aircraft_hangar"), ("Airport baggage claim", "airport_baggage_claim"),
        ("Airport baggage handling", "airport_baggage_handling"), ("Airport concourse", "airport_concourse"),
        ("Airport waiting area", "airport_waiting"), ("Gaming floor", "gaming_floor"),
        ("Exhibit gallery or museum", "exhibit_gallery_museum"), ("Assembly with fixed seats", "assembly_fixed_seats"),
        ("Assembly concentrated (chairs only, not fixed)", "assembly_concentrated"), ("Assembly standing space", "assembly_standing"),
        ("Assembly unconcentrated (tables and chairs)", "assembly_unconcentrated"), ("Bowling center", "bowling_center"),
        ("Business area", "business"), ("Concentrated business use area", "concentrated_business"),
        ("Courtroom (other than fixed seating)", "courtroom"), ("Day care", "day_care"), ("Dormitory", "dormitory"),
        ("Classroom", "classroom"), ("Shop or vocational room", "vocational_shop"), ("Exercise room", "exercise_room"),
        ("Group H-5 fabrication or manufacturing area", "h5_fabrication"), ("Industrial area", "industrial"),
        ("Information technology equipment facility", "information_technology"), ("Inpatient treatment area", "inpatient_treatment"),
        ("Outpatient area", "outpatient"), ("Institutional sleeping area", "institutional_sleeping"),
        ("Commercial kitchen", "commercial_kitchen"), ("Library reading room", "library_reading_room"),
        ("Library stack area", "library_stack"), ("Locker room", "locker_room"), ("Mall building (covered or open)", "mall"),
        ("Mercantile", "mercantile"), ("Storage, stock or shipping area", "storage_stock_shipping"),
        ("Parking garage", "parking_garage"), ("Residential", "residential"), ("Rink or pool", "rink_pool"),
        ("Rink or pool deck", "pool_deck"), ("Stage or platform", "stage_platform"), ("Warehouse", "warehouse"),
        ("Porch", "porch"), ("Balcony", "balcony"), ("Deck", "deck"), ("Terrace", "terrace"),
        ("Vestibule", "vestibule"));

    /// <summary>The words for a room that is outdoors, none of Table 1004.5's rows: such a room holds no occupant load
    /// of the table's and is read as the outside (the coordinator's decision, 2026-11-29).</summary>
    public static IReadOnlyList<string> Outdoor { get; } = ["porch", "balcony", "deck", "terrace"];

    public static IReadOnlyList<string> Words => Table.Words;

    /// <summary>The uses a home or apartment building holds, first in a room's menu in this order (Revit walkthrough
    /// test16: the menu opened on airport uses). Ithaca's residential districts are Gordium's first; a dwelling's rooms are
    /// residential, its plant and storage rooms, its entries and outdoor rooms, its garage, a gym or office.</summary>
    public static IReadOnlyList<string> HomeFirst { get; } =
        ["Residential", "Accessory storage or mechanical equipment room", "Vestibule", "Porch", "Balcony", "Deck", "Terrace",
         "Parking garage", "Exercise room", "Locker room", "Business area", "Storage, stock or shipping area", "Day care"];

    /// <summary>A room's menu: <see cref="HomeFirst"/>, then every other word A to Z; each of Table 1004.5's words once.</summary>
    public static IReadOnlyList<string> Menu { get; } =
        [.. HomeFirst, .. Table.Words.Except(HomeFirst, StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The row a typed word names: one of the words, or the row's own id ("business", "day_care"), in any case;
    /// null for anything else. The id is read as its row (review round 8: sent as typed, the checker matched it to its
    /// row while the add-in said it wasn't one, and "Business" in capitals didn't match), and always sent as the id.</summary>
    public static string? Of(string? word) =>
        Table.Of(word) ?? (word is null ? null
            : Table.Words.Select(w => Table.Of(w)!).FirstOrDefault(id => string.Equals(id, word.Trim(), StringComparison.OrdinalIgnoreCase)));

    /// <summary>The words in a sentence: separated by semicolons, since some hold a comma.</summary>
    public static string Listed => string.Join("; ", Table.Words);
}

/// <summary>The occupancy groups <c>Gordium: Occupancy groups</c> takes (BCNYS Chapter 3; code_scope.GROUPS).</summary>
public static class OccupancyGroupWords
{
    public static IReadOnlyList<string> Words { get; } =
        ["A-1", "A-2", "A-3", "A-4", "A-5", "B", "E", "F-1", "F-2", "H-1", "H-2", "H-3", "H-4", "H-5", "I-1", "I-2", "I-3",
         "I-4", "M", "R-1", "R-2", "R-3", "R-4", "S-1", "S-2", "U"];

    public static string Listed => string.Join(", ", Words);

    /// <summary>The groups typed, each as the book writes it, each once, in the book's order (a list, never one group:
    /// "A-2, F-1, S-2" is three), or null when any word isn't a group or none is typed (nothing sent).</summary>
    public static IReadOnlyList<string>? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var got = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => Words.FirstOrDefault(w => string.Equals(w, p, StringComparison.OrdinalIgnoreCase))).ToList();
        return got.Count > 0 && got.All(g => g is not null) ? Words.Where(w => got.Contains(w)).ToList() : null;
    }

    /// <summary>The mark's text for these groups: each once, in the book's order, separated by commas ("A-2, F-1, S-2");
    /// "" for none (not stated: never a default group). A word that isn't a group is never written.</summary>
    public static string Join(IEnumerable<string> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var set = groups.Select(g => Words.FirstOrDefault(w => string.Equals(w, g?.Trim(), StringComparison.OrdinalIgnoreCase)))
                        .OfType<string>().ToHashSet(StringComparer.Ordinal);
        return string.Join(", ", Words.Where(set.Contains));
    }

    /// <summary>What a text says, normalised: "" for blank (not stated), the groups joined in the book's order when it
    /// reads as groups, else the text as typed (unreadable: kept, so it is never taken for blank or for a group).</summary>
    public static string Normal(string? text) =>
        string.IsNullOrWhiteSpace(text) ? "" : Parse(text) is { } groups ? Join(groups) : text.Trim();

    /// <summary>The groups a text holds, each once (none for blank or unreadable text).</summary>
    public static IReadOnlySet<string> Set(string? text) =>
        (string.IsNullOrWhiteSpace(text) ? null : Parse(text))?.ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The text with <paramref name="group"/> ticked or unticked (the Setup form's tick list): the others kept.</summary>
    public static string Tick(string? text, string group, bool ticked)
    {
        ArgumentNullException.ThrowIfNull(group);
        var set = new HashSet<string>(Set(text), StringComparer.Ordinal);
        if (ticked)
            set.Add(group);
        else
            set.Remove(group);
        return Join(set);
    }
}

/// <summary>What a Group R-2's units are (<c>Gordium: R-2 sleeping units</c>) → <c>building.r2_sleeping_units</c>: all
/// sleeping units sends true, all dwelling units false, both sends nothing (not stated: both tables' rows need review).</summary>
public static class R2UnitWords
{
    public const string Both = "both";

    public static WordTable Table { get; } = new(
        ("All sleeping units", "true"), ("All dwelling units", "false"), ("Both", Both));
}

/// <summary>What latches or locks a door (<c>Gordium: Hardware</c>) → <c>doors[].hardware</c>
/// (model_measurement/routes/doors.py HARDWARE).</summary>
public static class HardwareWords
{
    public static WordTable Table { get; } = new(
        ("Panic or fire exit hardware", "panic"), ("Panic or fire exit hardware with an electric lock", "panic_electric"),
        ("Other latch or lock", "latch"), ("No latch or lock", "none"));
}

/// <summary>What an area well has to climb out by (<c>Gordium: Well ladder or steps</c>) →
/// <c>openings[].stated_well.ladder</c> (model_measurement/interior/openings.py LADDER_WORDS).</summary>
public static class WellLadderWords
{
    public static WordTable Table { get; } = new(
        ("Ladder", "ladder"), ("Steps", "steps"), ("Ladder blocked when open", "ladder_blocked"),
        ("Steps blocked when open", "steps_blocked"), ("None", "none"));

    public static string Listed => Table.Listed;
}

/// <summary>New building or work on an existing building (<c>Gordium: Project work</c>) → <c>building.existing_building_work</c>.</summary>
public static class ProjectWorkWords
{
    public static WordTable Table { get; } = new(("New building", "new"), ("Existing building work", "existing"));
}

/// <summary>The Existing Building Code's alteration levels (EBCNYS 602 to 604) → <c>building.alteration_level</c>
/// (code_scope.LEVELS).</summary>
public static class AlterationLevelWords
{
    public static WordTable Table { get; } = new(("Level 1", "level_1"), ("Level 2", "level_2"), ("Level 3", "level_3"));
}

/// <summary>The Existing Building Code's compliance methods (EBCNYS 301.3.1 to 301.3.3) → <c>building.existing_building_method</c>
/// (code_scope.METHODS).</summary>
public static class ExistingMethodWords
{
    public static WordTable Table { get; } = new(
        ("Prescriptive", "prescriptive"), ("Work area", "work_area"), ("Performance", "performance"));
}

/// <summary>The sprinkler systems <c>Gordium: Sprinkler system</c> takes → <c>building.sprinkler_system</c>.</summary>
public static class SprinklerWords
{
    public static WordTable Table { get; } = new(
        ("None", "none"), ("NFPA 13", "nfpa_13"), ("NFPA 13R", "nfpa_13r"), ("NFPA 13D", "nfpa_13d"));
}

/// <summary>Which interior exit stairways and ramps are smokeproof enclosures (<c>Gordium: Smokeproof enclosures</c>) →
/// <c>building.smokeproof_enclosures</c>: All true, None false, Some "some" (stated: never asked again, every check
/// shows; code_scope.SOME_SMOKEPROOF).</summary>
public static class SmokeproofWords
{
    public const string Some = "some";

    public static WordTable Table { get; } = new(("All", "true"), ("None", "false"), ("Some", Some));
}

/// <summary>The standpipe system's class (<c>Gordium: Standpipe system</c>) to <c>building.standpipe_system</c>
/// (code_scope.STANDPIPES).</summary>
public static class StandpipeWords
{
    public static WordTable Table { get; } = new(
        ("None", "none"), ("Class I", "class_i"), ("Class II", "class_ii"), ("Class III", "class_iii"));
}

/// <summary>The type of construction (<c>Gordium: Construction type</c>) to <c>building.construction_type</c>
/// (code_scope.CONSTRUCTION_TYPES), each word as BCNYS 602 and Table 601 write it.</summary>
public static class ConstructionTypeWords
{
    public static WordTable Table { get; } = new(
        ("IA", "IA"), ("IB", "IB"), ("IIA", "IIA"), ("IIB", "IIB"), ("IIIA", "IIIA"), ("IIIB", "IIIB"), ("IV-A", "IV-A"),
        ("IV-B", "IV-B"), ("IV-C", "IV-C"), ("IV-HT", "IV-HT"), ("VA", "VA"), ("VB", "VB"),
        (MoreThanOne, "mixed"));

    /// <summary>A building of more than one type (parts separated by fire walls, 503.1 and 706.1; 510.2's building
    /// above a 3-hour horizontal assembly): sent as <c>mixed</c>, so every rule that reads the type is a person's check,
    /// never one type's limits applied to the whole building (Chapters 5 and 6's B3, the to-do from #493's live eval).</summary>
    public const string MoreThanOne = "More than one type";
}

/// <summary>Which exit a door is (<c>Gordium: Exit</c>) → <c>doors[].exit_kind</c>, IBC 2009 1016.1's own list (the
/// route code's <c>EXIT_KINDS</c>).</summary>
public static class ExitKinds
{
    public const string Discharge = "exterior_at_discharge";
    public const string Enclosure = "exit_enclosure";
    public const string Passageway = "exit_passageway";
    public const string Horizontal = "horizontal_exit";
    public const string OutsideStair = "exterior_stair_or_ramp";

    public static WordTable Table { get; } = new(
        ("Exterior door at discharge", Discharge), ("Exit stair enclosure", Enclosure), ("Exit passageway", Passageway),
        ("Horizontal exit", Horizontal), ("Exterior exit stair or ramp", OutsideStair));

    public static IReadOnlyList<string> Words => Table.Words;

    public static string Listed => Table.Listed;
}

/// <summary>What a site slab is, as Chapter 325 sorts it (§325-3B BUILDING AREA, §325-18A, TERRACE OR PATIO).</summary>
public enum SlabKind
{
    /// <summary>A porch, deck, landing or ramp: "part of the building in both the determination of required yards and
    /// lot coverage" (§325-18A), so read as a building.</summary>
    Building,

    /// <summary>A patio, terrace or walk: "exempt from total lot coverage requirements", but one "above grade" may not
    /// be in a required yard (§325-3B). A walk is read as one: §325-3B has no walk, and TERRACE OR PATIO is "a level
    /// plane or surfaced patio ... less than 18 inches above grade, without a roof" (GREEN SPACE names "sidewalks or
    /// patios" together).</summary>
    Patio,

    /// <summary>A parking area, parking space or driveway: building area "shall not include parking areas and parking
    /// spaces" (§325-3B).</summary>
    Parking,
}

/// <summary>The words the architect may type in <c>Gordium: Site slab is</c>, each to its kind through a fixed table:
/// a word not in it is not stated, never a near guess.</summary>
public static class SlabKinds
{
    private static readonly (string Word, SlabKind Kind)[] Table =
    [
        ("Porch", SlabKind.Building), ("Deck", SlabKind.Building), ("Landing", SlabKind.Building), ("Ramp", SlabKind.Building),
        ("Patio", SlabKind.Patio), ("Terrace", SlabKind.Patio), ("Walk", SlabKind.Patio),
        ("Parking", SlabKind.Parking), ("Driveway", SlabKind.Parking),
    ];

    /// <summary>The words, in the list's order.</summary>
    public static IReadOnlyList<string> Words { get; } = Table.Select(t => t.Word).ToList();

    /// <summary>The kind for the architect's word (trimmed, any case), or null.</summary>
    public static SlabKind? Of(string? word) =>
        word is null ? null
        : Array.FindIndex(Table, t => string.Equals(t.Word, word.Trim(), StringComparison.OrdinalIgnoreCase)) is var i and >= 0
            ? Table[i].Kind : null;

    /// <summary>The site description's word for a slab left out (<c>left_out[].slab</c>): null for a building.</summary>
    public static string? Described(SlabKind? kind) => kind switch
    {
        null => "unmarked",
        SlabKind.Patio => "patio",
        SlabKind.Parking => "parking",
        _ => null,
    };
}

/// <summary>What <c>Gordium: Site object is</c> says an element is (review round 1: never a slab kind, which would let
/// a garage marked "Parking" leave every check).</summary>
public enum SiteObjectKind
{
    /// <summary>A porch, deck, landing or ramp (part of the building, §325-18A), or a garage, shed or carport (an
    /// accessory building, §325-25): measured as a building.</summary>
    Building,

    /// <summary>Not "constructed or erected on the ground" (§325-3B STRUCTURE): no yard waits on it; still an object
    /// on the lot not measured.</summary>
    NotAStructure,
}

/// <summary>The words the architect may type in <c>Gordium: Site object is</c>, through a fixed table: a word not in it
/// (a slab's "Patio" or "Driveway" too: read on Floors only) is not stated, never a near guess.</summary>
public static class SiteObjectKinds
{
    public const string NotAStructureWord = "Not a structure";
    public const string AccessoryWord = "Garage, shed or carport";

    private static readonly (string Word, SiteObjectKind Kind)[] Table =
    [
        ("Porch", SiteObjectKind.Building), ("Deck", SiteObjectKind.Building), ("Landing", SiteObjectKind.Building),
        ("Ramp", SiteObjectKind.Building), (AccessoryWord, SiteObjectKind.Building),
        (NotAStructureWord, SiteObjectKind.NotAStructure),
    ];

    /// <summary>The words, in the list's order.</summary>
    public static IReadOnlyList<string> Words { get; } = Table.Select(t => t.Word).ToList();

    /// <summary>The words as the architect reads them in a sentence (one of them holds commas).</summary>
    public static string Listed { get; } = string.Join(" / ", Table.Select(t => t.Word));

    /// <summary>The kind for the architect's word (trimmed, any case), or null.</summary>
    public static SiteObjectKind? Of(string? word) =>
        word is null ? null
        : Array.FindIndex(Table, t => string.Equals(t.Word, word.Trim(), StringComparison.OrdinalIgnoreCase)) is var i and >= 0
            ? Table[i].Kind : null;
}
