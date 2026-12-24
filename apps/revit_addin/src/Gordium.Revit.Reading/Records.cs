namespace Gordium.Revit.Reading;

// What the Revit layer reads from a model, as plain records: nothing here is a Revit type, so the reader's decisions
// (SiteReader) are built and tested on the Mac. The Revit layer (Windows, later) fills each record from the API
// named beside it, and decides nothing: it copies what Revit says. Every point is in Revit's internal coordinates
// and internal units (feet), exactly as the API gives it; the reader alone turns it into shared coordinates
// (RevitModel.InternalToShared). Where the API name is marked "to check", the Windows trial confirms that it gives
// what the record says (docs/revit/revit_reading_design.md, section 8).

/// <summary>One open Revit document (or a linked model's document, <see cref="RevitLink.Document"/>).</summary>
public sealed record RevitModel
{
    /// <summary>The file's name (<c>Document.Title</c>), for the description's <c>host.document</c>.</summary>
    public required string Document { get; init; }

    /// <summary>Revit's version (<c>Application.VersionNumber</c>), for <c>host.version</c>.</summary>
    public string Version { get; init; } = "";

    /// <summary>The project's length display unit (<c>Units.GetFormatOptions(SpecTypeId.Length).GetUnitTypeId()</c>):
    /// named in the description (<c>host.model_units</c>), and the unit the Setup form shows, takes and words a length
    /// mark in (<see cref="LengthUnits"/>), as Revit's own dialogs do. What is read and sent is always feet (Revit's
    /// internal unit), so no point read from the model is converted.</summary>
    public string DisplayUnits { get; init; } = "Feet";

    /// <summary>The project's area display unit (<c>Units.GetFormatOptions(SpecTypeId.Area).GetUnitTypeId()</c>): the
    /// unit the Setup form shows, takes and words an area mark in (<see cref="AreaUnits"/>), as Revit's own dialogs do.
    /// What is read and sent is always square feet (Revit's internal unit).</summary>
    public string AreaDisplayUnits { get; init; } = "SquareFeet";

    /// <summary>How near two curve ends must be to count as joined (<c>Application.VertexTolerance</c>, feet).</summary>
    public double VertexTolerance { get; init; } = 0.0005233;

    /// <summary>Internal coordinates to the project's shared (survey) coordinates:
    /// <c>ActiveProjectLocation.GetTotalTransform()</c>, or its inverse (which way round is to check). Identity for a
    /// model with no shared coordinates set. Ignored for a linked model's document (its placement in the host is
    /// <see cref="RevitLink.Transform"/>).</summary>
    public Transform3 InternalToShared { get; init; } = Transform3.Identity;

    /// <summary>The document's phases in order, first to last (<c>Document.Phases</c>), by id.</summary>
    public IReadOnlyList<string> Phases { get; init; } = [];

    /// <summary>The phases' names (<c>Phase.Name</c>), in <see cref="Phases"/>' order; empty when not read (a phase is
    /// then said by its id).</summary>
    public IReadOnlyList<string> PhaseNames { get; init; } = [];

    /// <summary>The phase checked, by id (<see cref="Reading.PhaseChecked.Decide"/>: the last phase anything is built or
    /// demolished in, or an empty one after it holding the Rooms), worked out by the Revit layer from every element's
    /// phases; null when not worked out (a made record, an older read): the last phase is then checked
    /// (<see cref="Reading.PhaseChecked.Of"/>).</summary>
    public string? PhaseChecked { get; init; }

    /// <summary>Why <see cref="PhaseChecked"/> is the phase checked, in words ("the last phase"), or null.</summary>
    public string? PhaseCheckedWhy { get; init; }

    /// <summary>The last phase any model element is built or demolished in, by id (the Revit layer's RevitPhases), or
    /// null where Revit couldn't tell or nothing is built: the phase the finished ground is built in
    /// (PhaseChecked.BuiltLastOf).</summary>
    public string? PhaseBuiltLast { get; init; }

    /// <summary>Every design option set (<c>DesignOption</c> elements grouped by their set).</summary>
    public IReadOnlyList<OptionSet> OptionSets { get; init; } = [];

    /// <summary>The option being edited (<c>DesignOption.GetActiveDesignOptionId</c>), or null for the main model.</summary>
    public string? ActiveOption { get; init; }

    /// <summary>The user worksets (<c>FilteredWorksetCollector</c>, <c>WorksetKind.UserWorkset</c>); empty when the
    /// model isn't workshared.</summary>
    public IReadOnlyList<WorksetRecord> UserWorksets { get; init; } = [];

    /// <summary>Every element of the document (<c>FilteredElementCollector(doc).WhereElementIsNotElementType()</c>),
    /// never a view's: hidden, isolated or cropped elements count. Property lines and picked lines go in
    /// <see cref="LotLines"/> too.</summary>
    public IReadOnlyList<RevitElement> Elements { get; init; } = [];

    /// <summary>Every element that can be a lot line: each property line, and each model line the architect could
    /// pick (<c>CurveElement</c>), with its curves.</summary>
    public IReadOnlyList<LotLineElement> LotLines { get; init; } = [];

    /// <summary>Every room, window and door, with Gordium's marks on it and on its type
    /// (<c>FilteredElementCollector(doc).OfCategory(...)</c> for <c>OST_Rooms</c>, <c>OST_Windows</c> and
    /// <c>OST_Doors</c>, <c>WhereElementIsNotElementType()</c>): the marking list's rows
    /// (docs/revit/revit_interior_reading_design.md, section 3).</summary>
    public IReadOnlyList<MarkedElement> Marked { get; init; } = [];

    /// <summary>Every parameter bound in the project (<c>Document.ParameterBindings</c>), for adding Gordium's marks
    /// without clashing (<see cref="MarkSetup"/>).</summary>
    public IReadOnlyList<BoundParameter> Bindings { get; init; } = [];

    /// <summary>Gordium's marks on Project Information (<c>Document.ProjectInformation</c>), by GUID: the project-wide
    /// ticks ("these are all the stairs").</summary>
    public IReadOnlyDictionary<Guid, MarkValue> ProjectMarks { get; init; } = new Dictionary<Guid, MarkValue>();

    /// <summary>Revit's own Project Address on Project Information (<c>ProjectInformation.Address</c>), as typed; null
    /// when blank or Revit's placeholder. The Setup form shows it in its address box when Gordium: Address is blank,
    /// written only when the architect looks it up or saves it.</summary>
    public string? ProjectAddress { get; init; }

    /// <summary>The beds drawn: each furniture instance whose family or type name says it is a bed
    /// (<see cref="SleepingRooms.IsBed"/>), with the room it stands in in the phase checked (<c>FamilyInstance.get_Room</c>):
    /// what the Sleeping rooms tab pre-ticks a room by besides its name. Empty when none, or not read.</summary>
    public IReadOnlyList<BedInRoom> Beds { get; init; } = [];

    /// <summary>The levels as the Setup form's stories count reads them (<see cref="StoryCount"/>): each level's name,
    /// elevation, whether rooms are drawn on it and whether it is marked Not a story; null when the Revit layer didn't
    /// read them (then nothing is counted or suggested).</summary>
    public IReadOnlyList<StoryLevel>? StoryLevels { get; init; }

    /// <summary>The grade plane's elevation (feet, the levels' datum) when the model states it, or null: the stories are
    /// then never suggested (Ben's tweak of 2026-12-06: only when the ground level is known). Not read from Revit yet.</summary>
    public double? GradePlane { get; init; }

    /// <summary>The house's inside beyond the marks (rooms' geometry, windows' placement, enclosed areas, links), for the
    /// interior reader (<see cref="InteriorReader"/>); null when the Revit layer didn't read it (the marking list alone).</summary>
    public InteriorRecords? Interior { get; init; }

    /// <summary>What the model draws of the building checklist's features (plan A2: elevators and lifts, ramps, shaft
    /// openings), for the Setup card's suggestions (<see cref="ChecklistFromModel"/>); null when the Revit layer didn't
    /// read them (then nothing is suggested or said).</summary>
    public IReadOnlyList<DrawnFeature>? Drawn { get; init; }

    /// <summary>The stairs and the railings this model draws (<see cref="NoneTicksDrawn.Stair"/>,
    /// <see cref="NoneTicksDrawn.Guard"/> for a railing on no stair, <see cref="NoneTicksDrawn.StairRailing"/> for one on a
    /// stair, <see cref="NoneTicksDrawn.UnreadRailing"/> for one in Railings that isn't a Revit Railing, listed apart and
    /// never a guard; each with its phase, design option and level), read for the Setup form (GOD-88: a blank "no stairs" tick
    /// isn't asked while stairs are drawn; GOD-82: listed beside "These are all …"); null when not read (every tick then
    /// asked). This model's own only: a linked model's aren't read.</summary>
    public IReadOnlyList<DrawnFeature>? StairsAndRailings { get; init; }

    /// <summary>What that read couldn't see (eval 2026-12-15, S1: a linked model not loaded or unreadable, a floor whose
    /// outline couldn't be read): a line it may hide is never said "none" and never covered by "None of the others".</summary>
    public IReadOnlyList<DrawnGap> DrawnGaps { get; init; } = [];
}

/// <summary>Something the checklist's read couldn't see: the kind of line it may hide (<see cref="ChecklistFromModel.Shaft"/>
/// …; null: every line read from the model) and why, in words ("linked model "Core.rvt" isn't loaded, so what it
/// draws isn't read"), and, for one in a linked model, the link instance's phase demolished and design option in this
/// model (A2's eval fixes: a gap from a link placed only in a secondary option, or demolished, isn't in the design
/// checked, so it leaves no line unsure).</summary>
public sealed record DrawnGap(string? Kind, string Words, string? PhaseDemolished = null, string? DesignOption = null)
{
    /// <summary>For one element that couldn't be read (its <see cref="Words"/> begin "1 " and <c>One</c>), the noun once
    /// and for many ("opening's outline", "openings' outlines"): those in the design checked are counted together
    /// ("2 openings' outlines couldn't be read": review round 3); null for a gap said as it is.</summary>
    public (string One, string Many)? Counted { get; init; }
}

/// <summary>One element the model draws of a checklist feature: its kind (<see cref="ChecklistFromModel.Elevator"/>,
/// <see cref="ChecklistFromModel.Ramp"/>, <see cref="ChecklistFromModel.Shaft"/>), its <c>UniqueId</c>, its name for the
/// words ("Elevator - Hydraulic : 3500 lb", "Shaft Opening"), its Revit category and its phase and design option; for
/// one in a linked model, the phase and design option of the link instance it is read through in this model (a link
/// inside a link: its top instance's), so a link placed only in a secondary option, or demolished, isn't read as
/// drawn (A2's eval fixes).</summary>
public sealed record DrawnFeature(string Kind, string UniqueId, string Name, string Category, string? PhaseDemolished = null,
                                  string? DesignOption = null)
{
    /// <summary>A shaft or floor opening a stair stands in (eval 2026-12-15, S2): it may be an interior exit stair's
    /// enclosure, which isn't one of the Shafts line's (Marks.ShaftsOrFloorOpenings; 1023), or an open stair's opening,
    /// which is: said apart, never sent to the checker as a shaft drawn.</summary>
    public bool AroundStair { get; init; }

    /// <summary>The linked model it is drawn in (its name), or null: this model (S1).</summary>
    public string? Linked { get; init; }

    /// <summary>The level it stands on (a stair's base level; a railing's own, or its stair's), by name, or null: not
    /// read (GOD-82: the Setup form lists the stairs and railings found by level).</summary>
    public string? Level { get; init; }

    /// <summary>That level's elevation (Revit's internal feet), to list the levels bottom up; null: not read.</summary>
    public double? LevelElevation { get; init; }

    /// <summary>A multistory stair (a sketched one repeated up, or one of a Revit multistory stair), or a railing on one:
    /// its copies aren't read yet (StairReader's blockers), so it is said not measured.</summary>
    public bool Multistory { get; init; }

    /// <summary>The level a multistory stair's highest copy reaches (its base is <see cref="Level"/>; for a railing on one,
    /// its stair's), or null: a stair of one storey, or one whose reach wasn't read.</summary>
    public string? TopLevel { get; init; }

    /// <summary>A stair or railing Gordium's read doesn't measure (GOD-82): in Stairs, neither a Revit Stair nor one
    /// sketched the old way (an in-place or loaded family: <see cref="Marks.AllStairs"/>, "drawn as a Revit stair"); in
    /// Railings, not a Revit Railing. Listed, said so; never counted as a guard.</summary>
    public bool NotRevit { get; init; }
}

/// <summary>A bed drawn in a room: the room's <c>UniqueId</c>, and the family and type names that say it is a bed.</summary>
public sealed record BedInRoom(string RoomId, string? Family, string? Type);

/// <summary>One parameter's value on an element, as Revit gives it: <c>Parameter.HasValue</c>, and by its
/// <c>StorageType</c> <c>AsInteger()</c> (a Yes/No is an integer, 1 or 0), <c>AsString()</c> or <c>AsDouble()</c>
/// (internal units: feet). The record copies; <see cref="Marks"/> decides what it means.</summary>
public sealed record MarkValue(bool HasValue, int? Integer = null, string? Text = null, double? Number = null);

/// <summary>A room, window or door, with Gordium's marks read from it and from its type, each by the mark's GUID
/// (<c>Element.get_Parameter(Guid)</c>; a mark the element doesn't have is absent from the map).</summary>
public sealed record MarkedElement
{
    /// <summary><c>Element.UniqueId</c>.</summary>
    public required string UniqueId { get; init; }

    /// <summary><c>OST_Rooms</c>, <c>OST_Windows</c> or <c>OST_Doors</c>.</summary>
    public required string BuiltInCategory { get; init; }

    /// <summary>A room's name (<c>ROOM_NAME</c>), or a window's or door's <c>Element.Name</c> (its type's name).</summary>
    public string? Name { get; init; }

    /// <summary>A room's <c>Room.Number</c>; a window's or door's Mark (<c>ALL_MODEL_MARK</c>).</summary>
    public string? Number { get; init; }

    /// <summary>A window's or door's family (<c>FamilyInstance.Symbol.FamilyName</c>); null for a room.</summary>
    public string? Family { get; init; }

    /// <summary>The type's <c>UniqueId</c> (<c>Element.GetTypeId()</c>), null for a room.</summary>
    public string? TypeUniqueId { get; init; }

    /// <summary>A window's or door's <c>Element.CreatedPhaseId</c>; a room's own phase (<c>ROOM_PHASE</c>: a room
    /// belongs to one phase); null when none.</summary>
    public string? PhaseCreated { get; init; }

    /// <summary><c>Element.DemolishedPhaseId</c>, or null.</summary>
    public string? PhaseDemolished { get; init; }

    /// <summary><c>Element.DesignOption</c>'s id, or null for the main model.</summary>
    public string? DesignOption { get; init; }

    /// <summary>A room's level's name (<c>Room.Level.Name</c>); null for a window or door, or a room with none. The
    /// Setup form's Sleeping rooms tab lists the rooms by it.</summary>
    public string? LevelName { get; init; }

    /// <summary>A room's placement (null for a window or door): <c>Room.Location</c> null is unplaced; a placed room
    /// with <c>Area</c> 0 is not enclosed when <c>GetBoundarySegments</c> gives no loop, else redundant (to check in
    /// Revit).</summary>
    public RoomPlacement? Placement { get; init; }

    /// <summary>A room's floor area as Revit computes it (<c>Room.Area</c>), in square feet (Revit's internal unit), or
    /// null: not a room, or not read. Shown beside the room on Setup's Rooms &amp; marks list (GOD-21); never measured from.</summary>
    public double? Area { get; init; }

    /// <summary>The instance marks, by the mark's GUID.</summary>
    public IReadOnlyDictionary<Guid, MarkValue> Instance { get; init; } = new Dictionary<Guid, MarkValue>();

    /// <summary>The type marks (read from the element's type), by the mark's GUID.</summary>
    public IReadOnlyDictionary<Guid, MarkValue> Type { get; init; } = new Dictionary<Guid, MarkValue>();

    /// <summary>A window's or door's type's Manufacturer (<c>ALL_MODEL_MANUFACTURER</c>), as typed; null when not set.</summary>
    public string? TypeManufacturer { get; init; }

    /// <summary>Its type's Model (<c>ALL_MODEL_MODEL</c>), as typed; null when not set.</summary>
    public string? TypeModel { get; init; }

    /// <summary>Its type's own Width and Height, feet, read as <see cref="OpeningRecord.TypeWidth"/> is; null when the
    /// type has none.</summary>
    public double? TypeWidth { get; init; }

    /// <inheritdoc cref="TypeWidth"/>
    public double? TypeHeight { get; init; }

    /// <summary>The makers' shared type parameters the clear-opening data names (<see cref="MakerClearOpenings.SharedParameters"/>:
    /// Marvin's Window Type and Vent Area), by GUID (<c>Element.get_Parameter(Guid)</c> on the type, never by name);
    /// an Area as Revit gives it (internal: sq ft).</summary>
    public IReadOnlyDictionary<Guid, MarkValue> TypeShared { get; init; } = new Dictionary<Guid, MarkValue>();

    /// <summary>What the architect already writes in Revit, read only for suggestions (RevitNotes: never a fact until they
    /// accept it; the labelling decision, 2026-12-05). Its instance Comments (<c>ALL_MODEL_INSTANCE_COMMENTS</c>), as
    /// typed; null when not set.</summary>
    public string? Comments { get; init; }

    /// <summary>Its type's Comments (<c>ALL_MODEL_TYPE_COMMENTS</c>), as typed; null when not set or a room.</summary>
    public string? TypeComments { get; init; }

    /// <summary>A room's Occupancy (<c>ROOM_OCCUPANCY</c>), as typed; null when not set or not a room.</summary>
    public string? Occupancy { get; init; }

    /// <summary>A room's Department (<c>ROOM_DEPARTMENT</c>), as typed; null when not set or not a room.</summary>
    public string? Department { get; init; }
}

/// <summary>Whether a Room is a room on the plan (Revit's own words for the others).</summary>
public enum RoomPlacement { Placed, Unplaced, NotEnclosed, Redundant }

/// <summary>One parameter bound in the project (an entry of <c>Document.ParameterBindings</c>).</summary>
/// <param name="Name"><c>Definition.Name</c>.</param>
/// <param name="Guid">A shared parameter's GUID (<c>SharedParameterElement.GuidValue</c>), null for a project
/// parameter that isn't shared.</param>
/// <param name="Kind">The definition's data type when it is one of the marks' (<c>Definition.GetDataType()</c> equal to
/// <c>SpecTypeId.Boolean.YesNo</c>, <c>String.Text</c> or <c>Length</c>), else null.</param>
/// <param name="DataType">The data type's <c>TypeId</c>, for the words.</param>
/// <param name="IsInstance">An <c>InstanceBinding</c> (else a <c>TypeBinding</c>).</param>
/// <param name="Categories">The binding's categories, by built-in name.</param>
public sealed record BoundParameter(string Name, Guid? Guid, MarkValueKind? Kind, string DataType, bool IsInstance,
                                    IReadOnlyList<string> Categories);

public sealed record OptionSet(string Id, string Name, IReadOnlyList<DesignOptionRecord> Options);

/// <summary>A design option (<c>DesignOption.IsPrimary</c>).</summary>
public sealed record DesignOptionRecord(string Id, string Name, bool IsPrimary);

/// <summary>A user workset (<c>Workset.IsOpen</c>).</summary>
public sealed record WorksetRecord(string Id, string Name, bool IsOpen);

/// <summary>What the element is, as far as the reader's sorting needs.</summary>
public enum ElementKind
{
    /// <summary>A system family element (a wall, a floor), a DirectShape, any other element.</summary>
    Ordinary,

    /// <summary>A <c>FamilyInstance</c>, loadable or in-place (<see cref="RevitElement.IsInPlace"/>).</summary>
    FamilyInstance,

    /// <summary>A model group (<c>Group</c>): never read itself, its members are their own elements.</summary>
    Group,

    /// <summary>A curtain wall's host wall (<c>Wall.CurtainGrid</c> not null): its panels and mullions are their own
    /// elements; it sends its own faces only if it has any.</summary>
    CurtainWallHost,

    /// <summary>A 3D CAD import (<c>ImportInstance</c>, not view-specific).</summary>
    CadImport,

    /// <summary>A <c>Toposolid</c>.</summary>
    Toposolid,

    /// <summary>A linked Revit model (<c>RevitLinkInstance</c>), with <see cref="RevitElement.Link"/>.</summary>
    LinkInstance,

    /// <summary>A coordination model (Navisworks, <c>CoordinationModelLinkUtils.IsCoordinationModelInstance</c>,
    /// Revit 2024 and later): drawn for show only, so Revit gives no geometry for it, yet it may hold a building.
    /// Left out as a linked model whose contents aren't known, wherever it stands.</summary>
    CoordinationModel,
}

/// <summary>Gordium's own marks on an element (proposed: a DirectShape carrying a Gordium parameter, as Rhino's
/// user text and layers).</summary>
public enum GordiumMark
{
    None,

    /// <summary>A floor block <c>start_site</c> drew; <see cref="RevitElement.FloorMark"/> holds "&lt;story&gt;;&lt;height&gt;".</summary>
    FloorBlock,

    /// <summary>One of the neighbourhood's objects (as Rhino's Gordium::Context layer).</summary>
    Context,

    /// <summary>A spot-grade marker (as a point on Rhino's Gordium::Grade), read at <see cref="RevitElement.Location"/>.</summary>
    SpotGrade,

    /// <summary>A finished-grade marker (as Gordium::Grade::Finished).</summary>
    FinishedGrade,
}

public enum CategoryType { Model, Annotation, Internal, AnalyticalModel }

/// <summary>One element.</summary>
public sealed record RevitElement
{
    /// <summary><c>Element.UniqueId</c>: the id the description sends.</summary>
    public required string UniqueId { get; init; }

    /// <summary>The category's built-in name (<c>BuiltInCategory</c>, such as <c>OST_Walls</c>): the reader sorts by
    /// it, never by the display name, which changes with Revit's language. Empty for an element with no category.</summary>
    public required string BuiltInCategory { get; init; }

    /// <summary>The category's display name (<c>Category.Name</c>, such as "Walls"): the description's <c>layer</c>,
    /// for the architect's reading only.</summary>
    public required string Category { get; init; }

    /// <summary><c>Category.CategoryType</c>. Only model elements are looked at, but a linked model and a CAD import
    /// whatever it says (whether "RVT Links" is a model category is to check).</summary>
    public CategoryType CategoryType { get; init; } = CategoryType.Model;

    /// <summary><c>Element.ViewSpecific</c>: drawn in one view only (a 2D CAD import, a detail): not looked at.</summary>
    public bool ViewSpecific { get; init; }

    /// <summary><c>Element.Name</c>, for <c>open_solid</c>'s words.</summary>
    public string? Name { get; init; }

    public ElementKind Kind { get; init; } = ElementKind.Ordinary;

    /// <summary><c>Family.IsInPlace</c>: only names it; an in-place family is sorted by its category like any other.</summary>
    public bool IsInPlace { get; init; }

    /// <summary>For a shared family nested in another (a sub-component), the <c>UniqueId</c> of the family instance it
    /// sits in (<c>FamilyInstance.SuperComponent</c>); null otherwise. Revit lists a shared nested family as its own
    /// element and leaves it out of its host's geometry (trial, 2026-11-19); the reader reads it as part of its host
    /// (SiteReader.Fold), as Rhino reads a nested block as part of its block.</summary>
    public string? SuperComponent { get; init; }

    public GordiumMark Mark { get; init; } = GordiumMark.None;

    /// <summary>A floor block's mark, "&lt;story&gt;;&lt;height drawn, ft&gt;" (as Rhino's <c>gordium:floor</c>).</summary>
    public string? FloorMark { get; init; }

    /// <summary>The architect's marks on the element itself, by the mark's GUID (<c>Element.get_Parameter(Guid)</c>; a
    /// mark it doesn't have is absent): read for Floors, for <see cref="Marks.SiteSlab"/>, and for the categories
    /// <see cref="Marks.SiteObject"/> is bound to (<see cref="Marks.SiteObjectCategories"/>).</summary>
    public IReadOnlyDictionary<Guid, MarkValue> InstanceMarks { get; init; } = new Dictionary<Guid, MarkValue>();

    /// <summary><c>Element.CreatedPhaseId</c>, or null when the element has no phase.</summary>
    public string? PhaseCreated { get; init; }

    /// <summary><c>Element.DemolishedPhaseId</c>, or null when it isn't demolished.</summary>
    public string? PhaseDemolished { get; init; }

    /// <summary><c>Element.DesignOption</c>'s id, or null for the main model.</summary>
    public string? DesignOption { get; init; }

    /// <summary><c>Element.WorksetId</c>, or null.</summary>
    public string? Workset { get; init; }

    /// <summary>Revit's own box, <c>Element.get_BoundingBox(null)</c>, or null when it gives none.</summary>
    public RevitBox? BoundingBox { get; init; }

    /// <summary><c>Element.get_Geometry(new Options { DetailLevel = Fine })</c>, no view, a family's
    /// <c>GeometryInstance</c> kept as one (<see cref="InstanceItem"/>) with its <c>GetInstanceGeometry()</c>; null
    /// when it returned null. Ignored when <see cref="GeometryFailed"/>.</summary>
    public IReadOnlyList<GeometryItem>? Geometry { get; init; }

    /// <summary>For a family instance only (families are where a part can be set to show at some detail levels and
    /// not others): <c>get_Geometry</c> at Medium and at Coarse detail, both lists' items together; null for any other
    /// element, or when both returned null. A part shown only at a coarser level is never missed: it makes the
    /// element's box bigger, and a building's gets a problem (reading design note, section 8, "Detail level").</summary>
    public IReadOnlyList<GeometryItem>? CoarserGeometry { get; init; }

    /// <summary><c>get_Geometry</c> threw (at any detail level read).</summary>
    public bool GeometryFailed { get; init; }

    /// <summary>A grade marker's point (<c>LocationPoint.Point</c>).</summary>
    public Xyz? Location { get; init; }

    /// <summary>For a linked model.</summary>
    public RevitLink? Link { get; init; }
}

/// <summary><c>BoundingBoxXYZ</c>: its corners in its own <c>Transform</c>.</summary>
public sealed record RevitBox(Xyz Min, Xyz Max, Transform3? Transform = null);

/// <summary>A linked Revit model, <c>RevitLinkInstance</c>.</summary>
/// <param name="Status">The link's <c>LinkedFileStatus</c> by name (<c>RevitLinkType.GetLinkedFileStatus()</c>):
/// only "Loaded" says its contents are known. A link nested as an overlay is not loaded in the host (to check).</param>
/// <param name="Transform">Where the linked model is placed (<c>GetTotalTransform()</c>): its internal coordinates
/// to the host's internal coordinates.</param>
/// <param name="Document">The linked document (<c>GetLinkDocument()</c>), null when not loaded.</param>
public sealed record RevitLink(string Status, Transform3 Transform, RevitModel? Document);

/// <summary>One piece of an element's geometry.</summary>
public abstract record GeometryItem;

/// <summary>A <c>Solid</c>: its faces and its edges.</summary>
public sealed record SolidItem(IReadOnlyList<FaceRecord> Faces, IReadOnlyList<EdgeRecord> Edges) : GeometryItem;

/// <summary>A <c>Face</c>.</summary>
/// <param name="Type">The face's class name: <c>PlanarFace</c>, <c>CylindricalFace</c>, <c>ConicalFace</c>,
/// <c>RuledFace</c>, <c>RevolvedFace</c>, <c>HermiteFace</c>. Only a PlanarFace can be sent.</param>
/// <param name="Loops"><c>GetEdgesAsCurveLoops()</c>: each loop's curves in order.</param>
/// <param name="Samples">A 7 × 7 grid of points over the face (<c>Face.Evaluate</c> over its own range: to
/// check), used only to tell where it stands in plan, never sent as a face.</param>
public sealed record FaceRecord(string Type, IReadOnlyList<IReadOnlyList<LoopCurve>> Loops, IReadOnlyList<Xyz> Samples);

/// <summary>One curve of a face's loop: its start point, and whether it is a <c>Line</c>. <c>Along</c>: for an arc, points
/// between its ends, the chords within 1/16 in of the arc and on the open side of it (the outline holds the face's
/// material), so its bulge is read (the arc-points PR: an arc's start alone never told a round hole's size or place);
/// null when not sent (a line, another curve, a record read before).</summary>
public sealed record LoopCurve(Xyz Start, bool IsLine, IReadOnlyList<Xyz>? Along = null);

/// <summary>An <c>Edge</c>: points along it (<c>Edge.Tessellate()</c>) and whether it has a second face
/// (<c>Edge.GetFace(1)</c> not null: to check that an open shell gives null).</summary>
public sealed record EdgeRecord(IReadOnlyList<Xyz> Along, bool HasSecondFace);

/// <summary>A <c>Mesh</c>: its vertices and triangles; <paramref name="IsClosed"/> null when Revit can't say (to check).</summary>
public sealed record MeshItem(IReadOnlyList<Xyz> Vertices, IReadOnlyList<(int A, int B, int C)> Triangles, bool? IsClosed) : GeometryItem;

/// <summary>A curve or a point in the geometry: never a building, skipped.</summary>
public sealed record LineworkItem : GeometryItem;

/// <summary>A <c>GeometryInstance</c> (a nested family): <c>GetInstanceGeometry()</c>, already placed; null when it
/// gives nothing.</summary>
public sealed record InstanceItem(IReadOnlyList<GeometryItem>? Items) : GeometryItem;

/// <summary>Any other geometry object (not a solid, mesh, curve, point or instance), by its class name.</summary>
public sealed record OtherItem(string TypeName) : GeometryItem;

/// <summary>An element that can be a lot line: a property line (<c>PropertyLine</c>: its curves from
/// <c>GetBoundary()</c> in Revit 2027, from its geometry in 2026, to check) or a model line. <paramref name="Unbound"/>:
/// how many of its curves have no ends (<c>Curve.IsBound</c> false: a full circle or ellipse drawn as one curve, or
/// an unbound line), left out of <paramref name="Curves"/> because they have no end points to give; the Revit layer
/// only counts them, and <see cref="LotReader"/> decides what they mean (the lot then needs review, never read
/// without them).</summary>
public sealed record LotLineElement(string UniqueId, bool IsPropertyLine, IReadOnlyList<LotCurve> Curves, int Unbound = 0);

/// <summary>One curve of a lot line: its ends; whether it is a <c>Line</c>; its length (<c>Curve.Length</c>); and,
/// for any other curve, a point at a normalised parameter 0..1 (<c>Curve.Evaluate(t, true)</c>).</summary>
public sealed record LotCurve(Xyz Start, Xyz End, bool IsLine, double Length = 0, Func<double, Xyz>? PointAt = null);
