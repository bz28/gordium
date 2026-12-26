using System.Globalization;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Revit layer of the architect's marks (docs/revit/revit_interior_reading_design.md, section 3): it copies the
/// project's parameter bindings and each room's, window's and door's marks into the reader's records
/// (Gordium.Revit.Reading/Records.cs), and does the steps <see cref="MarkSetup"/> decided. It decides nothing:
/// what a mark means, what to add and what the marking list shows are Gordium.Revit.Reading's, tested on the Mac.
/// </summary>
internal static class RevitMarks
{
    // levels for their "no rooms on this level" mark (a roof level's enclosed areas aren't rooms nobody drew)
    private static readonly BuiltInCategory[] Marked =
        [BuiltInCategory.OST_Rooms, BuiltInCategory.OST_Windows, BuiltInCategory.OST_Doors, BuiltInCategory.OST_Levels];

    /// <summary>The model's phases, design options and marked elements, with the project's bindings: what the
    /// marking list and (later) the interior reader need.</summary>
    internal static RevitModel Model(Document doc)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            return Model(doc, RevitPhases.Checked(doc));
        }
        finally
        {
            Reads = (Reads.Count + 1, Reads.Seconds + System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds);
        }
    }

    /// <summary>How many times <see cref="Model(Document)"/> has read a model, and its seconds in all, since Revit started
    /// (Revit's thread only): the check's log says what showing an answer spent on it (CheckProject.Answered's
    /// show_marks).</summary>
    internal static (int Count, double Seconds) Reads { get; private set; }

    private static RevitModel Model(Document doc, (string? Id, string? Why, string? BuiltLast) phase)
    {
        var drawn = ReadDrawn(doc);
        return new()
    {
        Document = doc.Title,
        Phases = doc.Phases.Cast<Phase>().Select(p => Id(p.Id)!).ToList(),
        PhaseNames = doc.Phases.Cast<Phase>().Select(p => p.Name).ToList(),
        // the phase checked (the proposed building: the last phase anything is built or demolished in, or an empty one
        // after it holding the Rooms), the same for the outside, the inside and the Setup form
        PhaseChecked = phase.Id,
        PhaseCheckedWhy = phase.Why,
        PhaseBuiltLast = phase.BuiltLast,
        OptionSets = new FilteredElementCollector(doc).OfClass(typeof(DesignOption)).Cast<DesignOption>()
            .GroupBy(o => o.get_Parameter(BuiltInParameter.OPTION_SET_ID)?.AsElementId() ?? ElementId.InvalidElementId)
            .Select(g => new OptionSet(Id(g.Key) ?? "", doc.GetElement(g.Key)?.Name ?? "",
                                       g.Select(o => new DesignOptionRecord(Id(o.Id)!, o.Name, o.IsPrimary)).ToList()))
            .ToList(),
        ActiveOption = Id(DesignOption.GetActiveDesignOptionId(doc)),
        Marked = Marked.SelectMany(c => new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType())
            .Select(e => Element(doc, e)).ToList(),
        Bindings = Bindings(doc),
        ProjectMarks = doc.ProjectInformation is { } info ? Values(info, Marks.GroupsSetForUse) : new Dictionary<Guid, MarkValue>(),
        // the Setup form shows and takes a length in the project's units, as Revit's own dialogs do
        DisplayUnits = doc.GetUnits().GetFormatOptions(SpecTypeId.Length).GetUnitTypeId().TypeId,
        AreaDisplayUnits = doc.GetUnits().GetFormatOptions(SpecTypeId.Area).GetUnitTypeId().TypeId,
        VertexTolerance = doc.Application.VertexTolerance,
        Elements = RevitRead.HouseOutline(doc),          // the site slabs' rows (SiteSlabs), no geometry
        // the Setup form's address box shows Revit's own Project Address while Gordium: Address is blank (never
        // Revit's placeholder), and its Sleeping rooms tab pre-ticks a room a bed is drawn in
        ProjectAddress = ReadProjectAddress(doc.ProjectInformation?.Address),
        Beds = ReadBeds(doc, phase.Id),
        // the levels for the Setup form's stories count (StoryCount): the grade plane isn't read here yet, so the stories
        // step shows the working per level (each level said, none suggested) and asks (Ben's tweak: a suggestion only
        // when the ground level is known)
        StoryLevels = ReadStoryLevels(doc, phase.Id),
        // what the model draws of the building checklist's features (plan A2): the Setup card's suggestions
        Drawn = drawn?.Features,
        // what that read couldn't see (a link not loaded, a floor's outline not read): such a line is never "none"
        DrawnGaps = drawn?.Gaps ?? [],
        // the stairs and the railings, each with its level: Setup doesn't ask a blank "no stairs" or "no guards" tick
        // while they are drawn (GOD-88), and lists them beside "These are all …" (GOD-82)
        StairsAndRailings = ReadStairsAndRailings(doc),
    };
    }

    /// <summary>An element's level, as Setup lists it and Show opens its plan (live check of #659, session 9: Show read
    /// Element.LevelId, invalid for a stair, so it found no plan and Revit asked to search its closed views): a stair's
    /// base level (STAIRS_BASE_LEVEL_PARAM), a railing's own base level, else the element's LevelId, else, for a railing
    /// on a host, its host's. Invalid when none is read.</summary>
    internal static ElementId LevelIdOf(Document doc, Element e)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(e);
        static bool Set(ElementId? id) => id is not null && id != ElementId.InvalidElementId;
        var id = e.Category?.BuiltInCategory == BuiltInCategory.OST_Stairs
            ? e.get_Parameter(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM)?.AsElementId()
            : e.get_Parameter(BuiltInParameter.STAIRS_RAILING_BASE_LEVEL_PARAM)?.AsElementId();
        if (!Set(id))
            id = e.LevelId;
        if (!Set(id) && e is Railing { HasHost: true } r && doc.GetElement(r.HostId) is { } host && host.Id != e.Id)
            id = LevelIdOf(doc, host);
        return id ?? ElementId.InvalidElementId;
    }

    /// <summary>The name of an element's type, or null.</summary>
    private static string? TypeName(Document doc, Element e) =>
        e.GetTypeId() is { } t && t != ElementId.InvalidElementId && doc.GetElement(t)?.Name is { Length: > 0 } n ? n : null;

    /// <summary>Every model element in Stairs (a stair however drawn: one Gordium's stair read doesn't measure, neither a
    /// Revit Stair nor one sketched the old way (<see cref="RevitInterior.LegacySketched"/>), said so), and every element
    /// in Railings: on a stair (hosted by one, component or sketched, or one of a stair's own railings, as
    /// StairReader.OnStair reads it: a handrail, or a guard along the stair), or on none (a guard, as the "no guards" tick
    /// reads one: GOD-88); one that isn't a Revit Railing (in-place or a family) listed, said not measured, never counted
    /// as a guard. Each with its phase, design option and level (a stair's base level, as the stair read takes it, and
    /// for a multistory stair the highest level it repeats to; a railing's own, else its stair's). Null when they can't be listed: then every tick is asked, as before, and
    /// the form says the list couldn't be made (GOD-82).</summary>
    private static List<DrawnFeature>? ReadStairsAndRailings(Document doc)
    {
        // named as the rest of Setup names an element (ElementNames: "Stair S1-1" by its Mark), each told apart: one with
        // no Mark by its type and Revit's id, which Select by ID finds (live check of #659: four stairs all "Stair")
        // with no Mark, by its type's name (live check of #659, session 9: a Stairs instance's own name is just "Stair",
        // so every stair read "Stair: Stair, id N"; its type, "Gordium stair 6.667\" x 11\"", tells them apart)
        string FoundName(Element e) =>
            e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { } mark && mark.Trim().Length > 0
                ? ElementNames.Of(e.Category?.Name, e.Name, null, mark, e.Id.Value)
                : $"{ElementNames.Of(e.Category?.Name, TypeName(doc, e) ?? e.Name, null, null, e.Id.Value)}, id {e.Id.Value.ToString(CultureInfo.InvariantCulture)}";
        try
        {
            static bool Set(ElementId? id) => id is not null && id != ElementId.InvalidElementId;
            ElementId LevelId(Element e) => LevelIdOf(doc, e);
            var stairs = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Stairs).WhereElementIsNotElementType()
                .Where(e => !e.ViewSpecific).ToList();
            // a stair's own railings (Revit's associated railings), as the stair read lists them (StairReader.OnStair)
            var ownRailings = new Dictionary<ElementId, Element>();
            foreach (var s in stairs.OfType<Stairs>())
                foreach (var id in s.GetAssociatedRailings())
                    ownRailings.TryAdd(id, s);
            // the stair a railing is on: one of a stair's own railings, or hosted by any stair (sketched ones too)
            Element? StairOf(Railing r) =>
                ownRailings.TryGetValue(r.Id, out var own) ? own
                : r.HasHost && doc.GetElement(r.HostId) is { Category.BuiltInCategory: BuiltInCategory.OST_Stairs } host ? host : null;
            bool OnStair(Railing r) => StairOf(r) is not null;
            Level? LevelOf(BuiltInParameter p, Element e) =>
                e.get_Parameter(p)?.AsElementId() is { } id && Set(id) ? doc.GetElement(id) as Level : null;
            // a multistory stair, as the stair read finds one (its copies aren't read yet: StairReader's blockers), and the
            // level its highest copy reaches: a sketched stair's multistory top; for a component stair in a Revit
            // multistory stair, its highest copy's base level (GetStairsPlacementLevels gives base levels) raised by the
            // stair's own height to the level there (review round 4: the highest base level left the top floor out),
            // or null when no level is there. Not multistory: a stair of one storey (its own top is the next level up).
            (bool Multistory, Level? Reaches) Repeats(Element e)
            {
                if (LevelOf(BuiltInParameter.STAIRS_MULTISTORY_TOP_LEVEL_PARAM, e) is { } top)
                    return (true, top);
                if (e is not Stairs s || !Set(s.MultistoryStairsId) || doc.GetElement(s.MultistoryStairsId) is not MultistoryStairs group)
                    return (false, null);
                var highest = group.GetStairsPlacementLevels(s).Select(id => doc.GetElement(id) as Level).OfType<Level>()
                    .OrderByDescending(l => l.Elevation).FirstOrDefault();
                if (highest is null || LevelOf(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM, s) is not { } own
                    || LevelOf(BuiltInParameter.STAIRS_TOP_LEVEL_PARAM, s) is not { } ownTop)
                    return (true, null);
                var reached = highest.Elevation + (ownTop.Elevation - own.Elevation);
                var there = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                    .Where(l => Math.Abs(l.Elevation - reached) < 0.01).ToList();
                // two levels at that height (a story and a datum): the building story, else none named (review round 5)
                if (there.Count > 1)
                    there = [.. there.Where(l => l.get_Parameter(BuiltInParameter.LEVEL_IS_BUILDING_STORY)?.AsInteger() == 1)];
                return (true, there.Count == 1 ? there[0] : null);
            }
            DrawnFeature Feature(string kind, Element e, bool notRevit)
            {
                var level = doc.GetElement(LevelId(e)) as Level;
                // a railing on a multistory stair repeats with it (review round 2 of #659): its stair's reach
                var (multistory, reaches) = kind == NoneTicksDrawn.Stair ? Repeats(e)
                    : kind == NoneTicksDrawn.StairRailing && e is Railing on && StairOf(on) is { } stair ? Repeats(stair) : (false, null);
                return new(kind, e.UniqueId, FoundName(e), e.Category?.Name ?? "", Id(e.DemolishedPhaseId), Id(e.DesignOption?.Id))
                {
                    Level = level?.Name, LevelElevation = level?.Elevation,
                    // a multistory stair: listed with the level it repeats to, said not measured (its copies aren't read)
                    Multistory = multistory,
                    TopLevel = multistory && reaches is not null && (level is null || reaches.Id != level.Id) ? reaches.Name : null,
                    NotRevit = notRevit,
                };
            }
            var list = stairs.Select(e => Feature(NoneTicksDrawn.Stair, e, notRevit: e is not Stairs && !RevitInterior.LegacySketched(doc, e))).ToList();
            foreach (var e in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StairsRailing).WhereElementIsNotElementType()
                         .Where(e => !e.ViewSpecific))
                list.Add(e is Railing r ? Feature(OnStair(r) ? NoneTicksDrawn.StairRailing : NoneTicksDrawn.Guard, r, notRevit: false)
                                        : Feature(NoneTicksDrawn.UnreadRailing, e, notRevit: true));
            return list;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The elements the building checklist reads (plan A2), in this model and in each linked model loaded
    /// (eval 2026-12-15, S1: a link's elevators, shafts and ramps were missed, yet the line said none): every Ramp; every
    /// Shaft Opening and floor opening (Revit's Opening by face or vertical on a floor), and every hole in a floor's own
    /// sketch (an opening cut by the floor's boundary: S1), each marked where a stair stands in it (S2: an interior exit
    /// stair's enclosure isn't one of the Shafts line's); every family instance in Vertical Circulation (Revit's own
    /// category for elevators and escalators since 2022: any but one named only a stair or ramp, a ramp read as a ramp),
    /// and in Specialty Equipment, Generic Models or Mechanical Equipment one whose family or type name says elevator,
    /// lift, escalator or moving walk (<see cref="ChecklistFromModel.IsElevator"/>); a dumbwaiter read as a shaft (its
    /// hoistway: <see cref="ChecklistFromModel.DumbwaiterWords"/>). Each with its phase and design option (a linked
    /// model's: its own phases can't be told against this one's, so only one never demolished there, and in no
    /// secondary design option, is read, carrying its top link instance's phase and design option in this model, so a
    /// link placed only in a secondary option, or demolished, is filtered as this model's own elements are). The gaps:
    /// what couldn't be read (a link not loaded or unreadable, a floor's or an opening's outline), each with the link
    /// instance's phase and option, so its lines are never said "none". Null when they can't be listed at all (then nothing is suggested
    /// or said).</summary>
    private static (List<DrawnFeature> Features, List<DrawnGap> Gaps)? ReadDrawn(Document doc)
    {
        try
        {
            var drawn = new List<DrawnFeature>();
            var gaps = new List<DrawnGap>();
            ReadDrawnIn(doc, null, null, null, drawn, gaps, 0);
            return (drawn, gaps);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return null;
        }
    }

    /// <summary>How deep links inside links are read (this model's links and theirs): deeper ones are a gap.</summary>
    private const int DrawnLinkDepth = 2;

    /// <param name="doc">The model read: this one, or a linked one.</param>
    /// <param name="link">The linked model's name, or null: this model.</param>
    /// <param name="linkDemolished">For a linked model, the phase its top link instance in this model is demolished in
    /// (A2's eval fixes: a linked element's own phases can't be told against this model's, but the instance's can).</param>
    /// <param name="linkOption">For a linked model, its top link instance's design option in this model: a link placed
    /// only in a secondary option isn't in the design checked, so neither is what it draws nor what it hides.</param>
    /// <param name="drawn">Where each feature the model draws is added.</param>
    /// <param name="gaps">Where each part of the model that couldn't be read is added.</param>
    /// <param name="depth">How many links deep this model sits (0: this model).</param>
    private static void ReadDrawnIn(Document doc, string? link, string? linkDemolished, string? linkOption,
                                    List<DrawnFeature> drawn, List<DrawnGap> gaps, int depth)
    {
        IEnumerable<Element> Of(BuiltInCategory c) =>
            new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType().Where(e => !e.ViewSpecific)
                .Where(e => link is null || (e.DemolishedPhaseId == ElementId.InvalidElementId && e.DesignOption is not { IsPrimary: false }));
        DrawnFeature Feature(string kind, Element e, string name, bool aroundStair = false) =>
            new(kind, e.UniqueId, name, (e.Category?.Name ?? "") + (link is null ? "" : $", in linked model \"{link}\""),
                link is null ? Id(e.DemolishedPhaseId) : linkDemolished, link is null ? Id(e.DesignOption?.Id) : linkOption)
            { AroundStair = aroundStair, Linked = link };
        DrawnGap Gap(string? kind, string words) => new(kind, words, linkDemolished, linkOption);
        // an element's phase and design option for the design checked: its own in this model, its link instance's in a link
        (string? Demolished, string? Option) InDesign(Element e) =>
            link is null ? (Id(e.DemolishedPhaseId), Id(e.DesignOption?.Id)) : (linkDemolished, linkOption);
        // the elements whose outline couldn't be read, one gap each with its own phase and option (review rounds 2 and
        // 3: a demolished or secondary-option one isn't in the design checked, so it leaves no line unsure; those that
        // are, are counted together by ChecklistFromModel.Of)
        void Unread(List<(string? Demolished, string? Option)> unreadIn, string one, string many)
        {
            foreach (var (demolished, option) in unreadIn)
                gaps.Add(new(ChecklistFromModel.Shaft, $"1 {one} couldn't be read" + (link is null ? "" : $" in linked model \"{link}\""),
                             demolished, option) { Counted = (one, many) });
        }
        var stairs = Of(BuiltInCategory.OST_Stairs).Select(e => e.get_BoundingBox(null)).OfType<BoundingBoxXYZ>().ToList();
        drawn.AddRange(Of(BuiltInCategory.OST_Ramps).Select(e => Feature(ChecklistFromModel.Ramp, e, e.Name)));
        // shafts: Shaft Openings and floor openings, each with whether a stair stands in it (S2); one whose outline or
        // box can't be read can't be told from a stair's enclosure, so it is a gap, never a sure shaft (A2's eval fixes)
        var openingsUnread = new List<(string? Demolished, string? Option)>();
        foreach (var c in new[] { BuiltInCategory.OST_ShaftOpening, BuiltInCategory.OST_FloorOpening })
            foreach (var e in Of(c))
            {
                var outline = e is Opening o ? OpeningOutline(o) : null;
                var box = e.get_BoundingBox(null);
                if (outline is null || box is null)
                {
                    openingsUnread.Add(InDesign(e));
                    continue;
                }
                drawn.Add(Feature(ChecklistFromModel.Shaft, e, e.Name, StairIn(stairs, outline, box.Min.Z, box.Max.Z)));
            }
        Unread(openingsUnread, "opening's outline", "openings' outlines");
        // holes in a floor's own sketch (S1): an inner loop of its boundary
        var unread = new List<(string? Demolished, string? Option)>();
        foreach (var floor in Of(BuiltInCategory.OST_Floors).OfType<Floor>())
        {
            List<List<(double X, double Y)>>? loops = null;
            try
            {
                if (doc.GetElement(floor.SketchId) is Sketch sketch)
                    loops = [.. sketch.Profile.Cast<CurveArray>().Select(loop => loop.Cast<Curve>().SelectMany(Points).ToList())];
            }
            catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                           or Autodesk.Revit.Exceptions.ArgumentException)
            {
                loops = null;
            }
            if (loops is null)
            {
                unread.Add(InDesign(floor));
                continue;
            }
            var box = floor.get_BoundingBox(null);
            foreach (var hole in ChecklistFromModel.Holes(loops))
                drawn.Add(Feature(ChecklistFromModel.Shaft, floor, $"hole in floor {floor.Name}",
                                  box is not null && StairIn(stairs, hole, box.Min.Z - 1, box.Max.Z + 1)));
        }
        Unread(unread, "floor's outline", "floors' outlines");
        foreach (var c in new[] { BuiltInCategory.OST_VerticalCirculation, BuiltInCategory.OST_SpecialityEquipment,
                                  BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_MechanicalEquipment })
            foreach (var fi in Of(c).OfType<FamilyInstance>())
            {
                var family = fi.Symbol?.Family?.Name;
                var type = fi.Symbol?.Name;
                var named = family is null ? type ?? fi.Name : type is null ? family : $"{family} : {type}";
                if (ChecklistFromModel.IsDumbwaiter(family) || ChecklistFromModel.IsDumbwaiter(type))
                    drawn.Add(Feature(ChecklistFromModel.Shaft, fi, named));       // its hoistway is a shaft (C2)
                else if (ChecklistFromModel.IsElevatorInstance(c.ToString(), family, type))
                    drawn.Add(Feature(ChecklistFromModel.Elevator, fi, named));
                else if (ChecklistFromModel.IsRampInstance(c.ToString(), family, type))
                    drawn.Add(Feature(ChecklistFromModel.Ramp, fi, named));   // a ramp family in Vertical Circulation
            }
        // the linked models (S1): each loaded one read the same way; one not loaded or unreadable is a gap
        // a link inside a link: read as its own elements are (never demolished there, in no secondary option there)
        var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
            .Where(li => link is null || (li.DemolishedPhaseId == ElementId.InvalidElementId && li.DesignOption is not { IsPrimary: false })).ToList();
        if (depth >= DrawnLinkDepth)
        {
            if (links.Count > 0)
                gaps.Add(Gap(null, $"linked model \"{link}\" holds linked models of its own, which aren't read"));
            return;
        }
        foreach (var li in links)
        {
            var name = li.Name;
            var where = link is null ? $"linked model \"{name}\"" : $"linked model \"{name}\" (in \"{link}\")";
            // the top link instance's phase and design option in this model, carried onto all it draws and hides (a link
            // inside it inherits them): filtered as this model's own elements are (SiteReader.InDesignChecked)
            var demolished = link is null ? Id(li.DemolishedPhaseId) : linkDemolished;
            var option = link is null ? Id(li.DesignOption?.Id) : linkOption;
            try
            {
                var linked = (doc.GetElement(li.GetTypeId()) as RevitLinkType)?.GetLinkedFileStatus() == LinkedFileStatus.Loaded
                    ? li.GetLinkDocument() : null;
                if (linked is null)
                    gaps.Add(new(null, $"{where} isn't loaded, so what it draws isn't read", demolished, option));
                else
                    ReadDrawnIn(linked, name, demolished, option, drawn, gaps, depth + 1);
            }
            catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                           or Autodesk.Revit.Exceptions.ArgumentException)
            {
                gaps.Add(new(null, $"{where} couldn't be read", demolished, option));
            }
        }
    }

    /// <summary>A curve's points in plan (its tessellation, the last point left to the next curve).</summary>
    private static IEnumerable<(double X, double Y)> Points(Curve c)
    {
        var points = c.Tessellate();
        return points.Take(Math.Max(1, points.Count - 1)).Select(p => (p.X, p.Y));
    }

    /// <summary>An opening's outline in plan: its rectangle or its sketched boundary; null when Revit gives neither.</summary>
    private static List<(double X, double Y)>? OpeningOutline(Opening o)
    {
        if (o.IsRectBoundary)
        {
            var r = o.BoundaryRect;
            return r is { Count: >= 2 } ? [(r[0].X, r[0].Y), (r[1].X, r[0].Y), (r[1].X, r[1].Y), (r[0].X, r[1].Y)] : null;
        }
        var points = o.BoundaryCurves?.Cast<Curve>().SelectMany(Points).ToList();
        return points is { Count: >= 3 } ? points : null;
    }

    /// <summary>Whether a stair (its box) stands in an outline: its box's plan centre inside it, its heights meeting
    /// <paramref name="low"/> to <paramref name="high"/> (S2).</summary>
    private static bool StairIn(List<BoundingBoxXYZ> stairs, IReadOnlyList<(double X, double Y)> outline, double low, double high) =>
        stairs.Any(b => b.Min.Z <= high && b.Max.Z >= low
                        && ChecklistFromModel.Inside(outline, ((b.Min.X + b.Max.X) / 2, (b.Min.Y + b.Max.Y) / 2)));

    /// <summary>Each level with its elevation (project datum, feet), whether a placed room of the phase checked is on it (an
    /// earlier phase's Room is the space as it was, never the proposed building's), and its Not a story mark (Yes); a
    /// level that can't be read is left out (the count then can't be told: never a suggestion).</summary>
    private static List<StoryLevel>? ReadStoryLevels(Document doc, string? phaseChecked)
    {
        try
        {
            var roomLevels = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType()
                                 .OfType<Autodesk.Revit.DB.Architecture.Room>().Where(r => r.Area > 0 && r.LevelId != ElementId.InvalidElementId
                                     && (phaseChecked is null || Id(r.get_Parameter(BuiltInParameter.ROOM_PHASE)?.AsElementId()) == phaseChecked))
                                 .Select(r => r.LevelId).ToHashSet();
            return [.. new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Select(l =>
                new StoryLevel(l.Name, l.ProjectElevation, roomLevels.Contains(l.Id),
                               l.get_Parameter(Marks.NotAStory.Guid) is { StorageType: StorageType.Integer } p && p.HasValue && p.AsInteger() == 1))];
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }
    }

    /// <summary>What Revit's Project Address holds in a new project until someone types one.</summary>
    private const string RevitPlaceholderAddress = "Enter address here";

    /// <summary>Revit's Project Address as typed, or null when blank or Revit's placeholder.</summary>
    internal static string? ReadProjectAddress(string? typed) =>
        Gordium.Worker.AddressLookupRun.OneLine(typed) is { Length: > 0 } line
        && !string.Equals(line, RevitPlaceholderAddress, StringComparison.OrdinalIgnoreCase) ? line : null;

    /// <summary>Each furniture instance whose family or type name says it is a bed (SleepingRooms.IsBed), with the room
    /// it stands in in the phase checked (<c>FamilyInstance.get_Room(phase)</c>: RevitPhases; the last phase where there is
    /// none); one with no room is left out (it pre-ticks nothing).</summary>
    private static List<BedInRoom> ReadBeds(Document doc, string? phaseChecked)
    {
        var phase = phaseChecked is not null && long.TryParse(phaseChecked, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? doc.GetElement(new ElementId(n)) as Phase : null;
        var beds = new List<BedInRoom>();
        foreach (var fi in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Furniture).WhereElementIsNotElementType().OfType<FamilyInstance>())
        {
            var family = fi.Symbol?.FamilyName;
            var type = fi.Symbol?.Name;
            if (!SleepingRooms.IsBed(family, type))
                continue;
            Room? room = null;
            try
            {
                room = phase is null ? fi.Room : fi.get_Room(phase);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { }      // no room to say: it pre-ticks nothing
            if (room is not null)
                beds.Add(new BedInRoom(room.UniqueId, family, type));
        }
        return beds;
    }

    private static MarkedElement Element(Document doc, Element e)
    {
        var type = doc.GetElement(e.GetTypeId());
        var size = e is FamilyInstance ? RevitInterior.TypeSize(type) : default((double? Width, double? Height));
        return new MarkedElement
        {
            UniqueId = e.UniqueId,
            BuiltInCategory = e.Category?.BuiltInCategory.ToString() ?? "",
            Name = e is Room ? e.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() : e.Name,
            Number = e is Room r ? r.Number : e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString(),
            Family = (e as FamilyInstance)?.Symbol?.FamilyName,
            TypeUniqueId = type?.UniqueId,
            PhaseCreated = Id(e is Room ? e.get_Parameter(BuiltInParameter.ROOM_PHASE)?.AsElementId() : e.CreatedPhaseId),
            PhaseDemolished = Id(e.DemolishedPhaseId),
            Placement = e is Room room ? Placement(room) : null,
            LevelName = (e as Room)?.Level?.Name,
            Area = (e as Room)?.Area,
            DesignOption = Id(e.DesignOption?.Id),
            Instance = Values(e),
            Type = type is null ? new Dictionary<Guid, MarkValue>() : Values(type),
            TypeManufacturer = type?.get_Parameter(BuiltInParameter.ALL_MODEL_MANUFACTURER)?.AsString(),
            TypeModel = type?.get_Parameter(BuiltInParameter.ALL_MODEL_MODEL)?.AsString(),
            TypeWidth = size.Width,
            TypeHeight = size.Height,
            TypeShared = type is null ? new Dictionary<Guid, MarkValue>() : Shared(type),
            // what the architect already writes, read for suggestions only (RevitNotes)
            Comments = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString(),
            TypeComments = e is Room ? null : type?.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_COMMENTS)?.AsString(),
            Occupancy = e is Room ? e.get_Parameter(BuiltInParameter.ROOM_OCCUPANCY)?.AsString() : null,
            Department = e is Room ? e.get_Parameter(BuiltInParameter.ROOM_DEPARTMENT)?.AsString() : null,
        };
    }

    /// <summary>The makers' shared type parameters the clear-opening data names, by GUID only (a firm's parameter of the
    /// same name is never read as the maker's), as Revit gives them (an Area in sq ft).</summary>
    private static Dictionary<Guid, MarkValue> Shared(Element type)
    {
        var values = new Dictionary<Guid, MarkValue>();
        foreach (var g in MakerClearOpenings.SharedParameters)
            if (type.get_Parameter(g) is { } p)
                values[g] = new MarkValue(p.HasValue, null,
                                          p.StorageType == StorageType.String ? p.AsString() : null,
                                          p.StorageType == StorageType.Double ? p.AsDouble() : null);
        return values;
    }

    /// <summary><see cref="Prefill"/>, never throwing: a type that can't be written, or a transaction Revit rolled back,
    /// counts nothing as filled and gives the reason (logged as <c>clear_fill_failed</c>, and shown by the dialog and
    /// the marking list), so it never stops the marking list or the check.</summary>
    internal static (List<ClearPrefill> Filled, string? Failed) TryPrefill(Document doc, RevitModel model, Dictionary<string, object?> log)
    {
        (List<ClearPrefill> Filled, string? Failed) result;
        try
        {
            result = Prefill(doc, model);
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            result = ([], $"{e.Message}; nothing was written");
        }
        log["clear_filled"] = result.Filled.Select(p => $"{p.TypeId} {p.Label}: {p.Source}").ToList();
        if (result.Failed is not null)
            log["clear_fill_failed"] = result.Failed;
        return result;
    }

    /// <summary>Writes each window type's draft clear opening (<see cref="ClearPrefills"/>: only types whose three
    /// marks are empty, in one transaction; never <c>Gordium: Clear confirmed</c>). A mark Revit won't set throws, and
    /// the transaction rolls back: nothing is filled half way. Returns the plans written, and why none were when Revit
    /// rolled the transaction back.</summary>
    internal static (List<ClearPrefill> Filled, string? Failed) Prefill(Document doc, RevitModel model)
    {
        var todo = ClearPrefills.Plan(model).Where(p => p.State == PrefillState.Fill).ToList();
        if (todo.Count == 0)
            return (todo, null);
        using var t = new Transaction(doc, "Gordium: fill the makers' clear openings (drafts to confirm)");
        t.Start();
        foreach (var p in todo)
        {
            var type = doc.GetElement(p.TypeId) ?? throw new InvalidOperationException($"no type {p.TypeId}");
            void Set(MarkDefinition m, Func<Parameter, bool> set)
            {
                var param = type.get_Parameter(m.Guid);
                // re-checked here: a mark set since the plan was read is never written over
                var taken = param is not null && (param.StorageType == StorageType.String
                    ? !string.IsNullOrWhiteSpace(param.AsString()) : param.HasValue);
                if (param is null || param.IsReadOnly || taken || !set(param))
                    throw new InvalidOperationException($"{m.Name} on {p.Label} couldn't be filled");
            }
            Set(Marks.ClearWidth, q => q.Set(p.ClearWidth!.Value));
            Set(Marks.ClearHeight, q => q.Set(p.ClearHeight!.Value));
            Set(Marks.ClearSource, q => q.Set(p.Source!));
        }
        // Revit rolls a transaction back (a failure it can't resolve, an element another user owns) by returning a
        // status, not by throwing: only a commit Revit reports done counts as filled
        var (filled, failed) = ClearPrefills.Outcome(todo, t.Commit().ToString());
        return (filled.ToList(), failed);
    }

    /// <summary>Writes <paramref name="writes"/> in ONE transaction named <paramref name="name"/> (one Ctrl+Z takes it
    /// all back): each on its element (or type; <see cref="SetupFacts.ProjectInformation"/> is Project Information), as
    /// Revit stores its kind. The one writer of the request files' marks (SetMarks) and the Setup form's Save and
    /// accepts. A write Revit refuses (no such parameter, read-only, Set false) is listed refused, never counted as
    /// written; with every write refused nothing is committed. Returns what was written, what was refused, and how the
    /// transaction ended (only "Committed" means the model holds them).</summary>
    internal static (List<string> Applied, List<string> Refused, string Status) Write(Document doc, string name, IReadOnlyList<MarkWrite> writes)
    {
        var applied = new List<string>();
        var refused = new List<string>();
        if (writes.Count == 0)
            return (applied, refused, "Nothing");
        using var t = new Transaction(doc, name);
        t.Start();
        foreach (var w in writes)
        {
            var e = w.Element == SetupFacts.ProjectInformation ? doc.ProjectInformation : doc.GetElement(w.Element);
            var p = e?.get_Parameter(w.Mark.Guid);
            var done = p is { IsReadOnly: false } && (w.Mark.Kind switch
            {
                MarkValueKind.YesNo or MarkValueKind.Integer => p.Set(w.Value.Integer!.Value),
                MarkValueKind.Length or MarkValueKind.Area => p.Set(w.Value.Number!.Value),
                _ => p.Set(w.Value.Text!),
            });
            (done ? applied : refused).Add($"{w.Label}: {w.Mark.Name} = {w.Value.Text ?? w.Value.Integer?.ToString(CultureInfo.InvariantCulture) ?? w.Value.Number?.ToString(CultureInfo.InvariantCulture)}" +
                                           (done ? "" : p is null ? " " + UseReadings.NoParameter : " (Revit refused it)"));
        }
        if (applied.Count == 0)
        {
            t.RollBack();
            return (applied, refused, "RolledBack");
        }
        return (applied, refused, t.Commit().ToString());
    }

    /// <summary>Each window's and door's rooms on its two sides in the phase checked (<c>FromRoom</c>, <c>ToRoom</c>:
    /// RevitPhases) and its level: what the Setup checklist's escape-opening and exit-door suggestions are based on
    /// (never sent).</summary>
    internal static List<OpeningSides> Sides(Document doc)
    {
        var last = RevitPhases.CheckedPhase(doc);
        var sides = new List<OpeningSides>();
        foreach (var c in new[] { BuiltInCategory.OST_Windows, BuiltInCategory.OST_Doors })
            foreach (var fi in new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType().OfType<FamilyInstance>())
            {
                Room? from = null, to = null;
                if (last is not null)
                {
                    try
                    {
                        from = fi.get_FromRoom(last);
                        to = fi.get_ToRoom(last);
                    }
                    catch (Autodesk.Revit.Exceptions.ApplicationException) { }     // no rooms read: no suggestion for it
                }
                var level = doc.GetElement(fi.LevelId) as Level;
                sides.Add(new OpeningSides(fi.UniqueId, from?.UniqueId, to?.UniqueId, level?.UniqueId, level?.Name, level?.ProjectElevation));
            }
        return sides;
    }

    /// <summary>Revit's own three states of a room that isn't on the plan: no <c>Location</c> (unplaced); placed
    /// with no area and no boundary loop (not enclosed); placed with a boundary but no area (redundant: another room
    /// holds the area). To check on real models.</summary>
    private static RoomPlacement Placement(Room room)
    {
        if (room.Location is null)
            return RoomPlacement.Unplaced;
        if (room.Area > 0)
            return RoomPlacement.Placed;
        var loops = room.GetBoundarySegments(new SpatialElementBoundaryOptions());
        return loops is null || loops.Count == 0 ? RoomPlacement.NotEnclosed : RoomPlacement.Redundant;
    }

    /// <summary>Every Gordium mark the element has, by GUID (never by name), as Revit gives it.</summary>
    internal static Dictionary<Guid, MarkValue> Values(Element e, params MarkDefinition[] more)
    {
        var values = new Dictionary<Guid, MarkValue>();
        foreach (var m in Marks.All.Concat(more))
        {
            if (e.get_Parameter(m.Guid) is not { } p)
                continue;
            values[m.Guid] = new MarkValue(
                p.HasValue,
                p.StorageType == StorageType.Integer ? p.AsInteger() : null,
                p.StorageType == StorageType.String ? p.AsString() : null,
                p.StorageType == StorageType.Double ? p.AsDouble() : null);
        }
        return values;
    }

    /// <summary>Every parameter bound in the project (<c>Document.ParameterBindings</c>).</summary>
    internal static List<BoundParameter> Bindings(Document doc)
    {
        var bound = new List<BoundParameter>();
        var it = doc.ParameterBindings.ForwardIterator();
        while (it.MoveNext())
        {
            if (it.Key is not { } def || it.Current is not ElementBinding binding)
                continue;
            Guid? guid = def is InternalDefinition internalDef && doc.GetElement(internalDef.Id) is SharedParameterElement shared
                ? shared.GuidValue : null;
            var dataType = def.GetDataType();
            MarkValueKind? kind = dataType == SpecTypeId.Boolean.YesNo ? MarkValueKind.YesNo
                : dataType == SpecTypeId.String.Text ? MarkValueKind.Text
                : dataType == SpecTypeId.Length ? MarkValueKind.Length
                : dataType == SpecTypeId.Area ? MarkValueKind.Area
                : dataType == SpecTypeId.Int.Integer ? MarkValueKind.Integer : null;
            bound.Add(new BoundParameter(def.Name, guid, kind, dataType.TypeId, binding is InstanceBinding,
                                         binding.Categories.Cast<Category>().Select(c => c.BuiltInCategory.ToString()).ToList()));
        }
        return bound;
    }

    private static ForgeTypeId Spec(MarkValueKind kind) => kind switch
    {
        MarkValueKind.YesNo => SpecTypeId.Boolean.YesNo,
        MarkValueKind.Text => SpecTypeId.String.Text,
        MarkValueKind.Length => SpecTypeId.Length,
        MarkValueKind.Area => SpecTypeId.Area,
        MarkValueKind.Integer => SpecTypeId.Int.Integer,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Does the steps that add or extend a mark, in one transaction, through a shared-parameter file of
    /// Gordium's own made for the purpose (the architect's own shared-parameter file is put back after, untouched).
    /// Returns the steps done.</summary>
    internal static List<MarkSetupStep> AddMarks(Document doc, Autodesk.Revit.ApplicationServices.Application app,
                                                 IReadOnlyList<MarkSetupStep> plan)
    {
        var todo = plan.Where(s => s.Action is MarkSetupAction.Add or MarkSetupAction.AddCategories).ToList();
        if (todo.Count == 0)
            return todo;
        var file = Path.Combine(Path.GetTempPath(), $"gordium_marks_{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, "");
        var theirs = app.SharedParametersFilename;
        try
        {
            app.SharedParametersFilename = file;
            var definitions = app.OpenSharedParameterFile()
                ?? throw new InvalidOperationException("Revit couldn't open Gordium's shared-parameter file " + file);
            var group = definitions.Groups.get_Item(Marks.Group) ?? definitions.Groups.Create(Marks.Group);
            using var t = new Transaction(doc, ResultRows.MarksTransaction);
            t.Start();
            foreach (var s in todo)
            {
                var m = s.Mark;
                var def = group.Definitions.get_Item(m.Name) ?? group.Definitions.Create(
                    new ExternalDefinitionCreationOptions(m.Name, Spec(m.Kind))
                    {
                        GUID = m.Guid, Description = m.Description, UserModifiable = true, Visible = true,
                    });
                var categories = app.Create.NewCategorySet();
                foreach (var c in s.Categories)
                    categories.Insert(Category.GetCategory(doc, Enum.Parse<BuiltInCategory>(c))
                                      ?? throw new InvalidOperationException($"no {c} category in this project"));
                ElementBinding binding = m.Binding == MarkBinding.Instance
                    ? app.Create.NewInstanceBinding(categories) : app.Create.NewTypeBinding(categories);
                var done = s.Action == MarkSetupAction.Add
                    ? doc.ParameterBindings.Insert(def, binding, GroupTypeId.Data)
                    : doc.ParameterBindings.ReInsert(def, binding, GroupTypeId.Data);
                if (!done)
                    throw new InvalidOperationException($"Revit didn't bind {m.Name} to {string.Join(", ", s.Categories)}");
            }
            t.Commit();
            return todo;
        }
        finally
        {
            app.SharedParametersFilename = theirs;
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    private static string? Id(ElementId? id) =>
        id is null || id == ElementId.InvalidElementId ? null : id.Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>"Mark facts": adds Gordium's marks to the project if they aren't there (design note, section 3: on first
/// use), fills the makers' clear openings as drafts, logs the marking list, and opens the Setup form in the Gordium
/// pane (docs/decisions/2026-11-22_setup_form.md), where the architect states the facts.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class MarkForEgressCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var doc = commandData.Application.ActiveUIDocument?.Document;
        if (doc is null || doc.IsFamilyDocument)
        {
            TaskDialog.Show("Gordium: Project details", "Open a project (not a family) to fill in its details.");
            return Result.Cancelled;
        }
        var log = new Dictionary<string, object?> { ["document"] = doc.Title };
        try
        {
            var plan = MarkSetup.Plan(RevitMarks.Bindings(doc));
            var added = RevitMarks.AddMarks(doc, commandData.Application.Application, plan);
            log["added"] = added.Select(s => $"{s.Action}: {s.Mark.Name} ({string.Join(", ", s.Categories)})").ToList();
            // the model with its inside read (as Read inside and a check read it), so the list's has-none ticks, their
            // conflicts and proposals are the reader's own
            var model = RevitInterior.Model(doc);
            // each window type a maker's formula covers, its three Clear marks empty: filled as a draft (never the
            // Clear confirmed stamp), then the model read again so the list shows what is now in it
            var (filled, failed) = RevitMarks.TryPrefill(doc, model, log);
            if (filled.Count > 0)
                model = RevitInterior.Model(doc);
            var list = MarkingList.Build(model, plan, clearWriteFailed: failed);
            log["clear_lines"] = list.ClearLines;
            // every element the list counts by type, by id
            var asked = StairReader.NotAStairSuggestions(model).DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.Says, StringComparer.Ordinal);
            log["stair_candidates"] = (model.Interior?.StairCandidates ?? [])
                .Select(c => $"{c.UniqueId} {c.BuiltInCategory.Replace("OST_", "")} \"{c.Name}\": {c.Kind}" +
                             (StairReader.InsideWindowOrDoor(c) ? " (inside its window or door: not a stair)" : "") +
                             (StairReader.ClearedByArchitect(c) ? $" (marked {Marks.NotAStair.Quoted} Yes: cleared by the architect)" : "") +
                             (asked.TryGetValue(c.UniqueId, out var says) ? $" ({says}: only suggested no stair, asked in the pane, not cleared)" : "")).ToList();
            log["unknown_area_each"] = InteriorReader.UnknownAreaWords(model);
            log["headline"] = list.Headline;
            log["has_none_conflicts"] = list.HasNoneConflicts;
            log["has_none"] = list.HasNoneLines;
            log["setup_problems"] = list.SetupProblems;
            log["room_blockers"] = list.RoomBlockers;
            log["unknown_areas"] = list.UnknownAreas;
            log["level_conflicts"] = list.LevelConflicts;
            log["stair_blockers"] = list.StairBlockers;
            log["not_a_stair_conflicts"] = list.NotAStairConflicts;
            log["not_a_stair"] = list.NotAStair;
            log["summary"] = list.Summary;
            log["rows"] = list.Rows.Select(r => new Dictionary<string, object?>
            {
                ["id"] = r.Id, ["kind"] = r.Kind.ToString(), ["label"] = r.Label, ["needs_marking"] = r.NeedsMarking,
                ["marks"] = r.Cells.ToDictionary(c => c.Mark.Name, c => (object?)new Dictionary<string, object?>
                {
                    ["state"] = c.State.ToString(), ["value"] = c.Value, ["words"] = c.Words, ["suggestion"] = c.Suggestion,
                }),
            }).ToList();
            Trial.Log("mark_for_egress", log);
            // the Setup form in the pane (design pass pieces 7 and 9, built): the facts to set, the checklist with its
            // counts and suggestions, in place of the dialog's text (the list above stays in the log)
            if (added.Count > 0 || filled.Count > 0 || failed is not null)
                ResultsPane.Say(ClearPrefills.StatusLine(added.Count, ClearPrefills.Head(filled.Count, failed)));
            SetupRun.Show(commandData.Application, doc);
            return Result.Succeeded;
        }
        catch (Exception e)
        {
            log["error"] = $"{e.GetType().Name}: {e.Message}";
            Trial.Log("mark_for_egress", log);
            TaskDialog.Show("Gordium: Project details", $"Failed: {e.GetType().Name}\n{e.Message}");
            message = e.Message;
            return Result.Failed;
        }
    }
}
