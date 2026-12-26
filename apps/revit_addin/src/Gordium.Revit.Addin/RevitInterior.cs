using System.Globalization;
using System.Runtime.ExceptionServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Gordium.Revit.Reading;
using Transform = Autodesk.Revit.DB.Transform;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Revit layer of the interior reader (docs/revit/revit_interior_reading_design.md, section 7, step 3): it copies
/// each room's boundary and what stands in, under and over it, each window's and door's placement, every enclosed
/// area on every level and every link into the reader's records (Gordium.Revit.Reading/InteriorRecords.cs), each from
/// the API member the record names. It decides nothing: what is sent, and what is left out and why, is
/// <see cref="InteriorReader"/>'s, tested without Revit. It runs on Revit's own thread.
/// </summary>
internal static class RevitInterior
{
    /// <summary>1/16 in, in feet.</summary>
    private const double Sixteenth = 1.0 / 16 / 12;

    /// <summary>The model with its marks (RevitMarks.Model) and its inside, ready for <see cref="InteriorReader.Read"/>:
    /// <see cref="Slices"/> run to its end in one go.</summary>
    internal static RevitModel Model(Document doc)
    {
        RevitModel? read = null;
        foreach (var _ in Slices(doc, m => read = m))
        {
        }
        return read!;
    }

    /// <summary>The inside read in pieces (docs/decisions/2026-12-01_read_without_freezing.md): it yields after each
    /// piece of work (a room, a window or door, each step after them; a progress line, or null), and hands the model to
    /// <paramref name="done"/> at its end. Run to its end in one go, it is the read as it always was.</summary>
    internal static IEnumerable<string?> Slices(Document doc, Action<RevitModel> done, InsideReuse? reuse = null)
    {
        var marks = ReadSteps.Time("inside.marks_model", () => RevitMarks.Model(doc));
        // the one place the turn is settled (the outside reader's)
        var toShared = ReadSteps.Time("inside.internal_to_shared", () => RevitRead.InternalToShared(doc));
        IReadOnlyList<WorksetRecord> worksets = doc.IsWorkshared
            ? new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset)
                .Select(w => new WorksetRecord(w.Id.IntegerValue.ToString(CultureInfo.InvariantCulture), w.Name, w.IsOpen)).ToList()
            : [];
        yield return "the marks";
        InteriorRecords? interior = null;
        using (ReadSteps.Step("inside.read"))
            foreach (var said in ReadSlices(doc, r => interior = r, reuse))
                yield return said;
        done(marks with { InternalToShared = toShared, UserWorksets = worksets, Interior = interior! });
    }

    /// <summary>The inside's records in one go (<see cref="ReadSlices"/> run to its end).</summary>
    internal static InteriorRecords Read(Document doc)
    {
        InteriorRecords? read = null;
        foreach (var _ in ReadSlices(doc, r => read = r))
        {
        }
        return read!;
    }

    /// <summary>The inside's records in pieces: each step in the order it was always read (the diagnostics in that
    /// order), a piece per room and per window or door, a piece per step after them.</summary>
    /// <remarks>GOD-6 PR 3: with <paramref name="reuse"/>, a room or a window or door it keeps (ReadReuse: nothing
    /// touched within its reach) is taken from the last read; every one, read or kept, is handed back to it with its
    /// reach, for the next read. Everything else is read again every time.</remarks>
    private static IEnumerable<string?> ReadSlices(Document doc, Action<InteriorRecords> done, InsideReuse? reuse = null)
    {
        // the phase checked (RevitPhases: the proposed building), never simply the last: its plan circuits, its rooms on
        // each door's two sides and its walls standing
        var phase = RevitPhases.CheckedPhase(doc);
        List<RoomRecord> rooms;
        List<OpeningRecord> openings;
        var diagnostics = new List<string>();
        List<StairRecord>? stairs;
        List<StairCandidate> candidates;
        List<RailingRecord>? railings;
        List<GroundRecord>? grounds;
        // each element's geometry worked out once for the rooms, openings, stairs and railings (the same element over
        // many rooms was read again for each): kept only until the door swings and the enclosed areas below, the
        // first steps that change the model (a plan view, a Room placed for the moment, each rolled back); nothing
        // before them changes anything, so what is kept is what would be read again (between slices of a read in
        // pieces nothing is kept for anyone else, and an edit begins the read again: SlicedRead)
        using (FacesKept.Open(Hits("inside.cache.faces")))
        using (BandPiecesKept.Open(Hits("inside.cache.band_pieces")))
        using (NearKept.Open(Hits("inside.cache.near")))
        using (BodilessKept.Open(Hits("inside.cache.bodiless")))
        using (ModelKept.Open())
        using (IndexKept.Open())
        {
            // each step timed and counted for the log's read_steps (never part of the records)
            // the grounds first: what stands round each window and door is looked for only where one is drawn (the reader reads a window's ground)
            grounds = ReadSteps.Time("inside.grounds", () => GroundsOf(doc, diagnostics));
            ReadSteps.Count("inside.grounds", grounds?.Count ?? 0);
            var anyGround = grounds is not { Count: 0 };
            reuse?.Ground(anyGround);
            yield return "the ground";
            using (ReadSteps.Step("inside.rooms"))
            {
                var all = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().OfType<Room>().ToList();
                rooms = new List<RoomRecord>(all.Count);
                for (var i = 0; i < all.Count; i++)
                {
                    var id = all[i].Id.Value;
                    if (reuse?.KeptRoom(id) is { } kept)
                    {
                        ReadSteps.Count("inside.rooms_kept");
                        rooms.Add(kept.Record);
                        reuse.Room(id, kept.Record, kept.Reach);
                    }
                    else
                    {
                        var room = RoomOf(doc, all[i]);
                        rooms.Add(room);
                        reuse?.Room(id, room, ReadReuse.RoomReach(room));
                    }
                    yield return $"rooms, {i + 1:N0} of {all.Count:N0}";
                }
            }
            ReadSteps.Count("inside.rooms", rooms.Count);
            using (ReadSteps.Step("inside.openings"))
            {
                var all = new[] { BuiltInCategory.OST_Windows, BuiltInCategory.OST_Doors }
                    .SelectMany(c => new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType().OfType<FamilyInstance>()).ToList();
                openings = new List<OpeningRecord>(all.Count);
                for (var i = 0; i < all.Count; i++)
                {
                    var id = all[i].Id.Value;
                    if (reuse?.KeptOpening(id) is { } kept)
                    {
                        ReadSteps.Count("inside.openings_kept");
                        openings.Add(kept.Record);
                        reuse.Opening(id, kept.Record, kept.Reach);
                    }
                    else
                    {
                        var opening = OpeningOf(doc, all[i], phase, anyGround);
                        openings.Add(opening);
                        reuse?.Opening(id, opening, OpeningReach(all[i]));
                    }
                    yield return $"windows and doors, {i + 1:N0} of {all.Count:N0}";
                }
            }
            ReadSteps.Count("inside.openings", openings.Count);
            // the design options (for the trial's log): what is read is the main model and, of each set, the option being
            // edited or else its primary; Revit's enclosed areas (plan circuits) are the main model's own
            var active = DesignOption.GetActiveDesignOptionId(doc);
            diagnostics.Add("design options: " + string.Join("; ", new FilteredElementCollector(doc).OfClass(typeof(DesignOption)).Cast<DesignOption>()
                .Select(o => $"{doc.GetElement(o.get_Parameter(BuiltInParameter.OPTION_SET_ID)?.AsElementId() ?? ElementId.InvalidElementId)?.Name}: " +
                             $"{o.Name}{(o.IsPrimary ? " (primary)" : "")}{(o.Id == active ? " (being edited)" : "")}")));
            (stairs, candidates) = ReadSteps.Time("inside.stairs", () => StairsOf(doc, diagnostics));
            yield return "stairs";
            railings = ReadSteps.Time("inside.railings", () => RailingsOf(doc, diagnostics));
            yield return "railings";
        }   // the geometry kept is let go here, before anything changes the model
        var coordination = CoordinationModels(doc, diagnostics);
        // each door's swing as its plan symbol draws it: in plan views made for the read, rolled back (after the kept
        // geometry is let go: this changes the model for the moment)
        var swings = ReadSteps.Time("inside.door_swings", () => SwingsOf(doc, diagnostics));
        openings = openings.Select(o => swings.TryGetValue(o.UniqueId, out var sw) ? o with { Swing = sw } : o).ToList();
        // each fixture drawn in plan alone: its plan lines, read the same way (the plan-symbol PR)
        var symbols = ReadSteps.Time("inside.plan_symbols", () => PlanSymbolsOf(doc, diagnostics));
        yield return "door swings";
        var areas = phase is null ? null : ReadSteps.Time("inside.enclosed_areas", () => Areas(doc, phase, diagnostics));
        yield return "enclosed areas";
        var links = ReadSteps.Time("inside.links", () => Links(doc));
        var ramps = ReadSteps.Time("inside.ramps", () => RampsOf(doc, diagnostics));
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
            .Select(l => new LevelRecord(l.UniqueId, l.Name, l.ProjectElevation)).ToList();
        var separation = ReadSteps.Time("inside.separation_lines", () => SeparationLinesOf(doc, diagnostics));
        var ratings = ReadSteps.Time("inside.wall_ratings", () => WallRatingsOf(doc, diagnostics));
        var elements = ReadSteps.Time("inside.table_601_elements", () => WallElementsOf(doc, diagnostics));
        var floors = ReadSteps.Time("inside.floor_ratings", () => FloorElementsOf(doc, diagnostics));
        var otherWallsAndFloors = ReadSteps.Time("inside.other_walls_floors", () => OtherWallsAndFloorsOf(doc, diagnostics));
        var roofElements = ReadSteps.Time("inside.roof_levels", () => RoofElementsOf(doc, diagnostics));
        var tallOthers = ReadSteps.Time("inside.tall_generic_mass", () => TallGenericOrMassOf(doc, diagnostics));
        var shafts = ReadSteps.Time("inside.shaft_openings", () => ShaftOpeningsOf(doc, diagnostics));
        var options = ReadSteps.Time("inside.design_options", () => DesignOptionsIn(doc, diagnostics));
        yield return "ramps, levels, walls' ratings and shafts";
        var gross = phase is null ? null : ReadSteps.Time("inside.gross_areas", () => GrossAreasOf(doc, phase, diagnostics));
        yield return "the floors' gross areas";
        done(new InteriorRecords
        {
            Rooms = rooms,
            Openings = openings,
            EnclosedAreas = areas,
            Links = links,
            Stairs = stairs,
            StairCandidates = candidates,
            Railings = railings,
            Ramps = ramps,
            CoordinationModels = coordination,
            Levels = levels,
            SeparationLines = separation,
            WallRatings = ratings,
            WallElements = elements,
            FloorElements = floors,
            OtherWallsAndFloors = otherWallsAndFloors,
            RoofElements = roofElements,
            TallGenericOrMass = tallOthers,
            ShaftOpenings = shafts,
            HasDesignOptions = options,
            GrossAreas = gross,
            Grounds = grounds,
            PlanSymbols = symbols,
            Diagnostics = diagnostics,
        });
    }

    /// <summary>What a window's or door's record was read from beyond the opening and its host (GOD-6 PR 3,
    /// ReadReuse.KeepOpening): what stands round it to its ground (<see cref="AroundOf"/>'s box), and its own faces;
    /// null when Revit gives it no box (then it is read again every time).</summary>
    private static Box3? OpeningReach(FamilyInstance fi)
    {
        if (fi.get_BoundingBox(null) is not { } b)
            return null;
        return ReadReuse.OpeningReach(Box3.Turned(P(b.Min), P(b.Max), b.Transform is { } bt ? T(bt) : Reading.Transform3.Identity));
    }

    /// <summary>How many coordination models the project holds; one when they can't be listed (what can't be listed
    /// could hold a stair).</summary>
    internal static int CoordinationModels(Document doc, List<string> diagnostics)
    {
        try
        {
            return Autodesk.Revit.DB.ExternalData.CoordinationModelLinkUtils.GetAllCoordinationModelInstanceIds(doc).Count;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add($"coordination models couldn't be listed ({x.GetType().Name}: {x.Message}): counted as one");
            return 1;
        }
    }

    /// <summary>A memo's hits and misses, added to the log's read_steps as <c>&lt;name&gt;.hits</c> and
    /// <c>&lt;name&gt;.misses</c> when its scope ends.</summary>
    private static Action<long, long> Hits(string name) => (hits, misses) =>
    {
        ReadSteps.Count(name + ".hits", hits);
        ReadSteps.Count(name + ".misses", misses);
    };

    /// <summary>Every room separation line (escape routes, section 10: where two rooms meet with no wall), by
    /// <c>UniqueId</c>; null when they couldn't be listed (then no passage is sent).</summary>
    private static List<string>? SeparationLinesOf(Document doc, List<string> diagnostics)
    {
        try
        {
            var lines = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_RoomSeparationLines)
                .WhereElementIsNotElementType().Select(e => e.UniqueId).ToList();
            diagnostics.Add($"room separation lines: {lines.Count}");
            return lines;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            diagnostics.Add($"the room separation lines couldn't be read ({x.GetType().Name}: {x.Message})");
            return null;
        }
    }

    /// <summary>Each level's exterior walls' outer faces, by Revit's own room logic (<see cref="RingOf"/>; the story's
    /// outlines, section 10), for each level with a placed Room, inside a transaction always rolled back. Each level's
    /// result says why when there is none; null when the document can't be changed for the moment.</summary>
    private static Dictionary<string, GrossArea>? GrossAreasOf(Document doc, Phase phase, List<string> diagnostics)
    {
        // Revit works a plan's enclosed areas out again only when a transaction is committed: so a transaction group,
        // its transactions committed and the whole group then rolled back (the model unchanged); that needs no
        // transaction open already
        if (doc.IsReadOnly || doc.IsModifiable)
        {
            diagnostics.Add("outer outlines: not read (the document is read-only or already in a transaction)");
            return null;
        }
        var walls = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().Where(w => !w.ViewSpecific).ToList();
        var planType = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList()
            .FirstOrDefault(v => v.ViewFamily == ViewFamily.FloorPlan);
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
        var rooms = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().OfType<Room>()
            .Where(r => r.Location is LocationPoint && r.Area > 0).ToList();
        var result = new Dictionary<string, GrossArea>(StringComparer.Ordinal);
        var withRooms = rooms.Select(r => r.LevelId).ToHashSet();
        foreach (var level in levels)
        {
            if (!rooms.Any(r => r.LevelId == level.Id))
                continue;
            var next = NextAbove(levels, level, withRooms);
            using var group = new TransactionGroup(doc, ResultRows.AreasTransaction);
            group.Start();
            ReadSteps.Count("inside.gross_areas.levels");
            try
            {
                result[level.UniqueId] = ReadSteps.Time("inside.gross_areas.ring",
                    () => RingOf(doc, phase, level, walls.Where(w => w.LevelId == level.Id).ToList(),
                                 walls.Where(w => Stands(w, level, next, phase)).ToList(), planType, diagnostics));
            }
            finally
            {
                using (ReadSteps.Step("inside.gross_areas.rollback"))
                    group.RollBack();                        // every transaction in it taken back: the model as it was
            }
        }
        return result;
    }

    /// <summary>Each door's swing as its own plan symbol draws it (<see cref="SwingDrawing"/>), by <c>UniqueId</c>:
    /// for each level with a door, a floor plan made for the read inside a transaction always rolled back (the model
    /// unchanged), at Fine detail, with no view template and no filters, the Doors category and every subcategory
    /// (Plan Swing among them) and every user workset shown, so neither a coarse or filtered view nor a hidden
    /// subcategory drops the arcs; each door's geometry in that view (<c>Options.View</c>), its arcs in a horizontal
    /// plane kept, nested families' included. A door it couldn't read says why; none drawn is an empty list, never
    /// read as a door that doesn't swing.</summary>
    internal static Dictionary<string, SwingDrawing> SwingsOf(Document doc, List<string> diagnostics)
    {
        var result = new Dictionary<string, SwingDrawing>(StringComparer.Ordinal);
        var doors = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Doors).WhereElementIsNotElementType()
            .OfType<FamilyInstance>().ToList();
        if (doors.Count == 0)
            return result;
        void All(string why)
        {
            foreach (var d in doors)
                result[d.UniqueId] = new SwingDrawing([], why);
        }
        if (doc.IsReadOnly || doc.IsModifiable)
        {
            All(doc.IsReadOnly ? "the model is read-only, so no plan view could be made to read its swing"
                               : "the model was in the middle of a change, so no plan view could be made to read its swing");
            return result;
        }
        var planType = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
            .FirstOrDefault(v => v.ViewFamily == ViewFamily.FloorPlan);
        if (planType is null)
        {
            All("the model has no floor plan view type, so no plan view could be made to read its swing");
            return result;
        }
        var worksets = doc.IsWorkshared
            ? new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).Select(w => w.Id).ToList()
            : new List<WorksetId>();
        using var t = new Transaction(doc, ResultRows.SwingsTransaction);
        Quiet(t);
        try
        {
            t.Start();
            foreach (var level in doors.GroupBy(d => d.LevelId))
            {
                if (doc.GetElement(level.Key) is not Level)
                {
                    foreach (var d in level)
                        result[d.UniqueId] = new SwingDrawing([], "it has no level, so no plan view could be made to read its swing");
                    continue;
                }
                ViewPlan view;
                try
                {
                    view = ViewPlan.Create(doc, planType.Id, level.Key);
                    view.ViewTemplateId = ElementId.InvalidElementId;
                    view.DetailLevel = ViewDetailLevel.Fine;
                    view.CropBoxActive = false;
                    foreach (var f in view.GetFilters().ToList())
                        view.RemoveFilter(f);
                    var category = Autodesk.Revit.DB.Category.GetCategory(doc, BuiltInCategory.OST_Doors);
                    foreach (var c in new[] { category }.Concat(category.SubCategories.Cast<Autodesk.Revit.DB.Category>()))
                        if (view.CanCategoryBeHidden(c.Id))
                            view.SetCategoryHidden(c.Id, false);
                    foreach (var w in worksets)
                        view.SetWorksetVisibility(w, WorksetVisibility.Visible);
                    doc.Regenerate();
                }
                catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                               or Autodesk.Revit.Exceptions.ArgumentException)
                {
                    foreach (var d in level)
                        result[d.UniqueId] = new SwingDrawing([], $"no plan view could be made on its level to read its swing ({x.GetType().Name}: {x.Message})");
                    continue;
                }
                var options = new Options { View = view, IncludeNonVisibleObjects = false };
                foreach (var d in level)
                    result[d.UniqueId] = ArcsOf(d, options);
            }
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            diagnostics.Add($"door swings couldn't be read ({x.GetType().Name}: {x.Message})");
            All($"its plan symbol couldn't be read ({x.GetType().Name}: {x.Message})");
        }
        finally
        {
            if (t.HasStarted() && !t.HasEnded())
                t.RollBack();                                // the views made for the read taken back: the model as it was
        }
        diagnostics.Add($"door swings: {result.Values.Count(r => r.NotRead is null && r.Arcs.Count > 0)} of {doors.Count} doors draw an arc in plan");
        return result;
    }

    /// <summary>Each instance of a category that stands on floors (<see cref="CategoryRoles"/>: casework, furniture,
    /// equipment, fixtures, generic models, columns, signs, every newer category too, GOD-14) with no 3D geometry (a plan
    /// symbol), by
    /// <c>UniqueId</c>, with its plan drawing (<see cref="PlanSymbol"/>): read as <see cref="SwingsOf"/> reads door swings,
    /// in a floor plan made for the read on its level (Fine, no template or filters, its categories and their
    /// subcategories and every user workset shown), inside a transaction always rolled back. Never null: an element whose
    /// drawing couldn't be read carries why (<see cref="PlanSymbol.NotRead"/>), and the route reader refuses its room.</summary>
    internal static Dictionary<string, PlanSymbol>? PlanSymbolsOf(Document doc, List<string> diagnostics)
    {
        var categories = RouteReader.ObstructionKinds.Keys.Select(k => Enum.TryParse<BuiltInCategory>(k, out var c) ? c : (BuiltInCategory?)null)
            .OfType<BuiltInCategory>().ToList();
        var fine = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false };
        var symbols = new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(categories)).WhereElementIsNotElementType()
            .OfType<FamilyInstance>().Where(e => !e.ViewSpecific && !HasBody(e, fine)).ToList();
        var result = new Dictionary<string, PlanSymbol>(StringComparer.Ordinal);
        if (symbols.Count == 0)
            return result;
        void All(string why)
        {
            foreach (var e in symbols)
                result[e.UniqueId] = new PlanSymbol([], [], why);
        }
        if (doc.IsReadOnly || doc.IsModifiable)
        {
            All("the model couldn't be changed for the moment, so no plan view could be made to read its plan symbol");
            return result;
        }
        var planType = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
            .FirstOrDefault(v => v.ViewFamily == ViewFamily.FloorPlan);
        if (planType is null)
        {
            All("the model has no floor plan view type, so no plan view could be made to read its plan symbol");
            return result;
        }
        var worksets = doc.IsWorkshared
            ? new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).Select(w => w.Id).ToList()
            : new List<WorksetId>();
        using var t = new Transaction(doc, ResultRows.SwingsTransaction);
        Quiet(t);
        try
        {
            t.Start();
            foreach (var level in symbols.GroupBy(e => e.LevelId))
            {
                if (doc.GetElement(level.Key) is not Level)
                {
                    foreach (var e in level)
                        result[e.UniqueId] = new PlanSymbol([], [], "it has no level, so no plan view could be made to read its plan symbol");
                    continue;
                }
                ViewPlan view;
                try
                {
                    view = ViewPlan.Create(doc, planType.Id, level.Key);
                    view.ViewTemplateId = ElementId.InvalidElementId;
                    view.DetailLevel = ViewDetailLevel.Fine;
                    view.CropBoxActive = false;
                    foreach (var f in view.GetFilters().ToList())
                        view.RemoveFilter(f);
                    foreach (var bic in categories)
                        if (Autodesk.Revit.DB.Category.GetCategory(doc, bic) is { } category)
                            foreach (var c in new[] { category }.Concat(category.SubCategories.Cast<Autodesk.Revit.DB.Category>()))
                                if (view.CanCategoryBeHidden(c.Id))
                                    view.SetCategoryHidden(c.Id, false);
                    foreach (var w in worksets)
                        view.SetWorksetVisibility(w, WorksetVisibility.Visible);
                    doc.Regenerate();
                }
                catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                               or Autodesk.Revit.Exceptions.ArgumentException)
                {
                    foreach (var e in level)
                        result[e.UniqueId] = new PlanSymbol([], [], $"no plan view could be made on its level to read its plan symbol ({x.GetType().Name}: {x.Message})");
                    continue;
                }
                var options = new Options { View = view, IncludeNonVisibleObjects = false };
                foreach (var e in level)
                    result[e.UniqueId] = SymbolOf(doc, e, options);
            }
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            diagnostics.Add($"plan symbols couldn't be read ({x.GetType().Name}: {x.Message})");
            All($"its plan symbol couldn't be read ({x.GetType().Name}: {x.Message})");
        }
        finally
        {
            if (t.HasStarted() && !t.HasEnded())
                t.RollBack();                                // the views made for the read taken back: the model as it was
        }
        diagnostics.Add($"plan symbols: {result.Values.Count(r => r.NotRead is null && r.Lines.Count > 0)} of {symbols.Count} plan-only fixtures read");
        return result;
    }

    /// <summary>Whether an element has any 3D body at Fine detail (a solid with faces, a mesh); one whose geometry can't be
    /// read counts as having one (it is read, and refused, as any other element).</summary>
    private static bool HasBody(Element e, Options options)
    {
        bool Any(GeometryElement g)
        {
            foreach (var o in g)
                switch (o)
                {
                    case Solid { Faces.Size: > 0 }:
                    case Mesh { NumTriangles: > 0 }:
                        return true;
                    case GeometryInstance gi when gi.GetInstanceGeometry() is { } inner && Any(inner):
                        return true;
                }
            return false;
        }
        try
        {
            return e.get_Geometry(options) is { } g && Any(g);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return true;
        }
    }

    /// <summary>An element's plan drawing in a view (<see cref="PlanSymbolsOf"/>), nested families' included: each curve
    /// lying level (its points within 1e-6 ft of one height) as its points (a line's ends; any other curve tessellated),
    /// with its subcategory's name and whether its line pattern is solid; each level face of a solid in the view (a
    /// filled or masking region) as all its loops (its outline and its holes).</summary>
    private static PlanSymbol SymbolOf(Document doc, Element e, Options options)
    {
        var lines = new List<PlanLine>();
        var fills = new List<IReadOnlyList<IReadOnlyList<Xyz>>>();
        var solidPattern = LinePatternElement.GetSolidPatternId();
        PlanLine Line(IList<XYZ> points, ElementId styleId)
        {
            string? style = null;
            bool? solid = null;
            if (doc.GetElement(styleId) is GraphicsStyle gs && gs.GraphicsStyleCategory is { } cat)
            {
                style = cat.Name;
                try
                {
                    solid = cat.GetLinePatternId(gs.GraphicsStyleType) == solidPattern;
                }
                catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException)
                {
                    solid = null;
                }
            }
            return new PlanLine(points.Select(P).ToList(), style, solid);
        }
        static bool Level(IList<XYZ> points) => points.Count > 1 && points.All(p => Math.Abs(p.Z - points[0].Z) <= 1e-6);
        void Walk(GeometryElement g)
        {
            foreach (var o in g)
                switch (o)
                {
                    case GeometryInstance gi when gi.GetInstanceGeometry() is { } inner:
                        Walk(inner);
                        break;
                    case Line l when Level([l.GetEndPoint(0), l.GetEndPoint(1)]):
                        lines.Add(Line([l.GetEndPoint(0), l.GetEndPoint(1)], l.GraphicsStyleId));
                        break;
                    case Curve c when c.Tessellate() is { } pts && Level(pts):
                        lines.Add(Line(pts, c.GraphicsStyleId));
                        break;
                    case PolyLine pl when pl.GetCoordinates() is { } pts && Level(pts):
                        lines.Add(Line(pts, pl.GraphicsStyleId));
                        break;
                    case Solid s:
                        foreach (Face f in s.Faces)
                            if (f is PlanarFace pf && Math.Abs(Math.Abs(pf.FaceNormal.Z) - 1) < 1e-6)
                                // every loop (its outline and its holes: a skeptic, a ring counter's masking region)
                                fills.Add(pf.GetEdgesAsCurveLoops().Select(loop => (IReadOnlyList<Xyz>)loop
                                    .SelectMany(c => c is Line ? new[] { c.GetEndPoint(0) } : c.Tessellate().Take(Math.Max(1, c.Tessellate().Count - 1)))
                                    .Select(P).ToList()).ToList());
                        break;
                }
        }
        try
        {
            if (e.get_Geometry(options) is not { } g)
                return new PlanSymbol([], [], "Revit gave no plan geometry for it");
            Walk(g);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return new PlanSymbol([], [], $"its plan geometry couldn't be read ({x.GetType().Name}: {x.Message})");
        }
        return new PlanSymbol(lines, fills) { Family = (e as FamilyInstance)?.Symbol?.FamilyName };
    }

    /// <summary>The arcs in a horizontal plane a door's geometry gives in a view (<see cref="SwingsOf"/>), nested
    /// families' included, internal.</summary>
    private static SwingDrawing ArcsOf(FamilyInstance door, Options options)
    {
        var arcs = new List<SwingArc>();
        void Walk(GeometryElement g)
        {
            foreach (var o in g)
                switch (o)
                {
                    case GeometryInstance gi when gi.GetInstanceGeometry() is { } inner:
                        Walk(inner);
                        break;
                    case Arc { IsBound: true } a when Math.Abs(Math.Abs(a.Normal.Z) - 1) < 1e-6:
                        arcs.Add(new SwingArc(P(a.Center), a.Radius, P(a.Evaluate(0.5, true))));
                        break;
                }
        }
        try
        {
            if (door.get_Geometry(options) is not { } g)
                return new SwingDrawing([], "Revit gave no plan geometry for it");
            Walk(g);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return new SwingDrawing([], $"its plan geometry couldn't be read ({x.GetType().Name}: {x.Message})");
        }
        return new SwingDrawing(arcs);
    }

    /// <summary>The model's doors alone, each with its swing as drawn (<see cref="SwingsOf"/>), for the model build's
    /// read-back (ModelBuild): read as the check reads them, nothing else of the model.</summary>
    internal static RevitModel DoorsModel(Document doc)
    {
        var phase = RevitPhases.CheckedPhase(doc);
        var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false };
        var doors = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Doors).WhereElementIsNotElementType()
            .OfType<FamilyInstance>().Select(fi => OpeningOf(doc, fi, phase, false)).ToList();   // swings only: no ground read
        var swings = SwingsOf(doc, []);
        return new RevitModel
        {
            Document = doc.Title,
            InternalToShared = RevitRead.InternalToShared(doc),
            Interior = new InteriorRecords { Openings = doors.Select(o => swings.TryGetValue(o.UniqueId, out var sw) ? o with { Swing = sw } : o).ToList() },
        };
    }

    /// <summary>A transaction whose warnings are dismissed (no dialog in a read), its errors rolling it back.</summary>
    private static void Quiet(Transaction t)
    {
        var o = t.GetFailureHandlingOptions();
        o.SetFailuresPreprocessor(new DismissWarnings());
        o.SetClearAfterRollback(true);
        t.SetFailureHandlingOptions(o);
    }

    private sealed class DismissWarnings : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
        {
            foreach (var f in a.GetFailureMessages().Where(f => f.GetSeverity() == FailureSeverity.Warning).ToList())
                a.DeleteWarning(f);
            return FailureProcessingResult.Continue;
        }
    }

    /// <summary>A wall's plan footprint (<see cref="WallFootprint"/>): the end points of its solids' edges, tessellated,
    /// so a wall's true extent whatever its location line; its bounding box where it has no solid; no corners where
    /// neither can be read (StoryOutlines then sends no outline: it can't show the wall is inside it). Never a crash.</summary>
    private static WallFootprint FootprintOf(Wall w, Level level)
    {
        string? mark = null;
        var bounding = false;
        try
        {
            mark = w.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
            bounding = Bounds(w, level);
            var points = new List<Xyz>();
            if (w.WallType?.Kind == WallKind.Curtain && w.Location is LocationCurve { Curve: Line line })
            {                                            // a curtain wall: its line, its width either side (its panels
                var (a, b) = (line.GetEndPoint(0), line.GetEndPoint(1));   // and mullions are elements of their own)
                var n = new XYZ(-(b - a).Normalize().Y, (b - a).Normalize().X, 0) * Math.Max(w.Width / 2, 1.0 / 12);
                return new WallFootprint(w.UniqueId, mark, bounding, [P(a + n), P(b + n), P(b - n), P(a - n)]);
            }
            if (w.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false }) is { } geometry)
                foreach (var solid in WallSolids(geometry))
                    foreach (Edge edge in solid.Edges)
                        points.AddRange(edge.Tessellate().Select(P));
            if (points.Count == 0 && w.get_BoundingBox(null) is { } box)
                points = [P(box.Min), P(new XYZ(box.Max.X, box.Min.Y, box.Min.Z)), P(box.Max), P(new XYZ(box.Min.X, box.Max.Y, box.Min.Z))];
            return new WallFootprint(w.UniqueId, mark, bounding, points);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return new WallFootprint(w.UniqueId, mark, bounding, []);
        }
    }

    private static IEnumerable<Solid> WallSolids(GeometryElement geometry)
    {
        foreach (var obj in geometry)
            if (obj is Solid { Volume: > 0 } s)
                yield return s;
            else if (obj is GeometryInstance gi)
                foreach (var inner in WallSolids(gi.GetInstanceGeometry()))
                    yield return inner;
    }

    /// <summary>The next story up: the elevation of the lowest level above this one's room computation height that has
    /// a Room placed on it (internal ft), so a datum level (a slab top, a plate height) never cuts the story short; 1,000
    /// ft up where there is none (every wall above read: more refusals at worst, never fewer walls read). Review round 5:
    /// the Building Story flag can be set on a datum level, so it isn't read.</summary>
    private static double NextAbove(List<Level> levels, Level level, HashSet<ElementId> withRooms)
    {
        var cut = level.ProjectElevation + (level.get_Parameter(BuiltInParameter.LEVEL_ROOM_COMPUTATION_HEIGHT)?.AsDouble() ?? 4.0);
        return levels.Where(l => withRooms.Contains(l.Id) && l.ProjectElevation > Math.Max(cut, level.ProjectElevation + 1e-6))
                     .Select(l => l.ProjectElevation).DefaultIfEmpty(level.ProjectElevation + 1000).Min();
    }

    /// <summary>Whether the wall stands on the story, whichever level it is based on (a veneer from the foundation to
    /// the roof stands on every story): anywhere from just above the level up to the next story; in the phase read (new
    /// or existing in it) and in the main model or a primary design option. Stacked walls' parents are left out (their
    /// member walls are read); a room-bounding curtain wall too (the ring Room stops at it).</summary>
    private static bool Stands(Wall w, Level level, double nextZ, Phase phase)
    {
        try
        {
            if (w.IsStackedWall || (w.WallType?.Kind == WallKind.Curtain && Bounds(w, level) && AtCut(w, level)))
                return false;                            // a curtain wall the ring Room stops at; any other is read
            if (w.DesignOption is { IsPrimary: false })
                return false;
            var status = w.GetPhaseStatus(phase.Id);
            if (status is not (ElementOnPhaseStatus.New or ElementOnPhaseStatus.Existing))
                return false;
            return w.get_BoundingBox(null) is not { } box || (box.Min.Z < nextZ && box.Max.Z > level.ProjectElevation + 1e-6);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return true;                                 // unread: kept, and its footprint says so if it can't be read
        }
    }

    /// <summary>Whether the wall stands at the level's room computation height (where Revit works out room outlines).</summary>
    private static bool AtCut(Wall w, Level level)
    {
        var z = level.ProjectElevation + (level.get_Parameter(BuiltInParameter.LEVEL_ROOM_COMPUTATION_HEIGHT)?.AsDouble() ?? 4.0);
        return w.get_BoundingBox(null) is { } box && box.Min.Z <= z + 1e-6 && box.Max.Z >= z - 1e-6;
    }

    /// <summary>Whether the wall is read as one Revit's ring Room stops at on this level: set Room Bounding, and not
    /// ending below the level's room computation height (where Revit works out room outlines; 4 ft by default). A
    /// room-bounding wall that ends below it (a wainscot drawn as its own wall, a knee wall) doesn't stop the room, so it
    /// is read as not bounding: beyond the outline within 3 ft, the outline is refused (review round 3). One wholly above
    /// it (a gable end, a parapet, the next story's wall lapping down) stays bounding: refused only where it lies
    /// beyond the outline, never for standing in the exterior walls' band (review round 4).</summary>
    private static bool Bounds(Wall w, Level level)
    {
        if (w.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING)?.AsInteger() == 0)
            return false;
        var z = level.ProjectElevation + (level.get_Parameter(BuiltInParameter.LEVEL_ROOM_COMPUTATION_HEIGHT)?.AsDouble() ?? 4.0);
        return w.get_BoundingBox(null) is not { } box || box.Max.Z >= z - 1e-6;
    }

    /// <summary>The level's exterior walls' outer faces by Revit's own room logic: room separation lines drawn as a
    /// rectangle 20 ft beyond the level's walls, a Room placed in the ring between it and the building, its boundary at
    /// the finished faces read (doors and windows don't break a room's boundary; interior walls never touch this one),
    /// the rectangle's loop dropped. The lines and the Room are each made in a committed transaction (Revit works a
    /// plan's enclosed areas out again only on a commit) inside the transaction group <see cref="GrossAreasOf"/> rolls
    /// back. Each loop's corners and area, and each side with what bounds it, are logged.</summary>
    private static GrossArea RingOf(Document doc, Phase phase, Level level, List<Wall> walls, List<Wall> standing, ViewFamilyType? planType,
                                    List<string> diagnostics)
    {
        GrossArea No(string why) => new(null, new Dictionary<string, double>(), why);
        var boxes = walls.Select(w => w.get_BoundingBox(null)).OfType<BoundingBoxXYZ>().ToList();
        if (boxes.Count == 0)
            return No("no wall stands on the level");
        if (planType is null)
            return No("the model has no floor plan view type to draw the ring's lines in");
        const double Beyond = 20;
        double x0 = boxes.Min(b => b.Min.X) - Beyond, y0 = boxes.Min(b => b.Min.Y) - Beyond, x1 = boxes.Max(b => b.Max.X) + Beyond, y1 = boxes.Max(b => b.Max.Y) + Beyond;
        var z = level.ProjectElevation;
        try
        {
            HashSet<ElementId> lines;
            using (var draw = new Transaction(doc, "Gordium: the ring's lines (taken back)"))
            {
                Quiet(draw);
                draw.Start();
                // the level's own floor plan when it has one (else one made for the moment), in the phase rooms are read in
                var view = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().ToList()
                    .FirstOrDefault(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan && v.GenLevel?.Id == level.Id)
                    ?? ViewPlan.Create(doc, planType.Id, level.Id);
                view.get_Parameter(BuiltInParameter.VIEW_PHASE)?.Set(phase.Id);
                var sketch = SketchPlane.Create(doc, level.Id);
                var ring = new CurveArray();
                XYZ[] corners = [new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z)];
                for (var i = 0; i < 4; i++)
                    ring.Append(Line.CreateBound(corners[i], corners[(i + 1) % 4]));
                lines = doc.Create.NewRoomBoundaryLines(sketch, ring, view).Cast<ModelCurve>().Select(c => c.Id).ToHashSet();
                if (ReadSteps.Time("inside.gross_areas.lines_commit", draw.Commit) != TransactionStatus.Committed)
                    return No("Revit didn't keep the ring's lines");
            }
            var circuits = ReadSteps.Time("inside.gross_areas.topology",
                () => doc.get_PlanTopology(level, phase)?.Circuits?.Cast<PlanCircuit>().ToList()) ?? [];
            var ringCircuit = circuits.OrderByDescending(c => c.Area).FirstOrDefault();
            var expected = (x1 - x0) * (y1 - y0);
            diagnostics.Add($"outer outline of {level.Name}: {lines.Count} separation lines drawn round ({x0:0.#}, {y0:0.#})-({x1:0.#}, {y1:0.#}), " +
                            $"{circuits.Count} enclosed areas, the largest {ringCircuit?.Area:0.#} sq ft (the rectangle {expected:0.#})");
            Room room;
            using (var place = new Transaction(doc, "Gordium: the ring's Room (taken back)"))
            {
                Quiet(place);
                place.Start();
                if (ringCircuit is not null && !ringCircuit.IsRoomLocated && ringCircuit.Area > expected / 2)
                {
                    room = doc.Create.NewRoom(phase);
                    doc.Create.NewRoom(room, ringCircuit);
                }
                else
                    room = doc.Create.NewRoom(level, new UV(x0 + Beyond / 2, y0 + Beyond / 2));   // the ring's point, 10 ft outside the walls
                if (ReadSteps.Time("inside.gross_areas.room_commit", place.Commit) != TransactionStatus.Committed)
                    return No("Revit didn't keep the ring's Room");
            }
            diagnostics.Add($"outer outline of {level.Name}: the ring Room {(room.Area > 0 ? "closed" : "not closed")}, {room.Area:0.#} sq ft");
            if (room.Area <= 0)
                return No($"the Room placed round the building isn't enclosed (Revit gives it no area: the largest enclosed area is {ringCircuit?.Area:0.#} sq ft)");
            var loops = room.GetBoundarySegments(new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish });
            var widths = new Dictionary<string, double>(StringComparer.Ordinal);
            var building = loops.Where(l => !l.All(seg => lines.Contains(seg.ElementId))).Select(loop => (IReadOnlyList<BoundarySegmentRecord>)loop.Select(seg =>
            {
                var c = seg.GetCurve();
                var by = doc.GetElement(seg.ElementId);
                if (by is Wall w)
                    widths[w.UniqueId] = w.Width;
                return new BoundarySegmentRecord(P(c.GetEndPoint(0)), P(c.GetEndPoint(1)), c is Line, by?.UniqueId);
            }).ToList()).ToList();
            diagnostics.Add($"outer outline of {level.Name}: the ring Room has {loops.Count} loops; the building's: " +
                            string.Join("; ", building.Select(l =>
                            {
                                var p = l.Select(seg => seg.Start).ToList();
                                var area = Math.Abs(p.Select((a, i) => a.X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * a.Y).Sum()) / 2;
                                return $"{l.Count} corners, {area:0.#} sq ft";
                            })));
            // each side and what bounds it, so a side the reader can't use can be found in the model
            foreach (var l in loops.Where(l => !l.All(seg => lines.Contains(seg.ElementId))))
                diagnostics.Add($"outer outline of {level.Name}, sides: " + string.Join(" ", l.Select(seg =>
                {
                    var c = seg.GetCurve();
                    var by = doc.GetElement(seg.ElementId);
                    return $"({c.GetEndPoint(0).X:0.###},{c.GetEndPoint(0).Y:0.###})-({c.GetEndPoint(1).X:0.###},{c.GetEndPoint(1).Y:0.###}) " +
                           $"{by?.Category?.BuiltInCategory.ToString().Replace("OST_", "") ?? "none"} {by?.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString()};";
                })));
            // every wall standing on the level (based on it or not) with its footprint: one beyond the outline (a veneer
            // not set Room Bounding) or one in the exterior walls that isn't room-bounding keeps the outline from being
            // sent (StoryOutlines.Of)
            var footprints = ReadSteps.Time("inside.gross_areas.walls", () => standing.Select(w => FootprintOf(w, level)).ToList());
            diagnostics.Add($"outer outline of {level.Name}: {footprints.Count} walls read against it " +
                            $"({footprints.Count(f => f.RoomBounding)} bounding, {footprints.Count(f => f.Corners.Count == 0)} unread); " +
                            $"Building Story {level.get_Parameter(BuiltInParameter.LEVEL_IS_BUILDING_STORY)?.AsInteger().ToString() ?? "not given"}");
            return new GrossArea(building, widths, null, footprints);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add($"outer outline of {level.Name}: Revit refused ({x.GetType().Name}: {x.Message})");
            return No($"Revit refused ({x.Message})");
        }
    }

    /// <summary>The door's host wall's side faces (<c>HostObjectUtils.GetSideFaces</c>, exterior then interior), each a
    /// plane; null when the host isn't a wall, a side has no face, a face isn't planar (a curved wall) or Revit refuses
    /// (a curtain wall): then the door's place in its wall isn't read.</summary>
    private static List<WallFace>? SidesOf(Element? host)
    {
        if (host is not Wall wall)
            return null;
        try
        {
            var sides = new List<WallFace>();
            foreach (var side in new[] { ShellLayerType.Exterior, ShellLayerType.Interior })
            {
                var refs = HostObjectUtils.GetSideFaces(wall, side);
                if (refs is null || refs.Count == 0)
                    return null;
                foreach (var r in refs)
                {
                    if (wall.GetGeometryObjectFromReference(r) is not PlanarFace f)
                        return null;
                    sides.Add(new WallFace(P(f.Origin), P(f.FaceNormal)));
                }
            }
            return sides;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return null;
        }
    }

    // ---- stairs (step 4) ---------------------------------------------------------------------------------------

    private static readonly Options Fine = new() { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false };

    /// <summary>Every component stair with its runs, and everything else in Stairs, Railings and Generic Models (and
    /// every multistory stair) as something that could be a stair the reader doesn't walk. View-specific elements (a
    /// stair path, a tag) aren't model elements and aren't listed.</summary>
    private static (List<StairRecord>? Stairs, List<StairCandidate> Candidates) StairsOf(Document doc, List<string> diagnostics)
    {
        var stairs = new List<StairRecord>();
        var candidates = new List<StairCandidate>();
        try
        {
            foreach (var e in Models(doc, BuiltInCategory.OST_Stairs))
            {
                if (e is Stairs s)
                    stairs.Add(StairOf(doc, s, diagnostics));
                else if (LegacySketched(doc, e))
                    stairs.Add(SketchedStairOf(doc, e, diagnostics));
                else
                    candidates.Add(Candidate(e));
            }
            foreach (var e in Models(doc, BuiltInCategory.OST_StairsRailing).Where(e => e is not Railing))
                candidates.Add(Candidate(e));
            foreach (var e in Models(doc, BuiltInCategory.OST_GenericModel))
                candidates.Add(Candidate(e));
            foreach (var m in new FilteredElementCollector(doc).OfClass(typeof(MultistoryStairs)).ToList())
                candidates.Add(new StairCandidate(m.UniqueId, m.Category?.BuiltInCategory.ToString() ?? "OST_MultistoryStairs", m.Name,
                                                  "a multistory stair", Id(m.DemolishedPhaseId), Id(m.DesignOption?.Id)));
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            diagnostics.Add($"the stairs couldn't be read ({x.GetType().Name}: {x.Message})");
            return (null, candidates);
        }
        diagnostics.Add($"stairs: {stairs.Count(s => !s.Sketched)} component stairs ({stairs.Where(s => !s.Sketched).Sum(s => s.Runs.Count)} runs), " +
                        $"{stairs.Count(s => s.Sketched)} sketched the old way, {candidates.Count} other elements that could be one " +
                        $"({candidates.Count(StairReader.InsideWindowOrDoor)} of them generic models nested inside a window or door, not a stair); " +
                        "nested and not inside their window or door: " + string.Join(", ", candidates
                            .Where(c => c.NestedIn is { Count: > 0 } && !StairReader.InsideWindowOrDoor(c)).Take(10)
                            .Select(c => $"{c.Name} in {string.Join(" in ", c.NestedIn!.Select(h => h.BuiltInCategory.Replace("OST_", "")))}")));
        foreach (var c in candidates.Where(c => c.Family is not null).Take(200))
        {
            var size = c.Family!.Size is { } z ? FormattableString.Invariant($"{z.X * 12:0.##} x {z.Y * 12:0.##} x {z.Z * 12:0.##} in")
                : c.Family.NothingSolid ? "nothing solid" : "not read";
            diagnostics.Add($"stair candidate {c.UniqueId} \"{c.Name}\": family \"{c.Family.FamilyName}\", {c.Family.Placement}, " +
                            $"host {c.Family.HostCategory ?? "none"}, OmniClass {c.Family.OmniClass ?? "-"}, Assembly {c.Family.AssemblyCode ?? "-"}, " +
                            $"own size {size}" + (c.NestedIn is { Count: > 0 } n ? $", nested in {n[0].BuiltInCategory}" : ""));
        }
        return (stairs, candidates);
    }

    /// <summary>Every model element in Ramps (step 6: a ramp drawn contradicts "this house has no ramps"); null when
    /// they couldn't be listed.</summary>
    private static List<RampRecord>? RampsOf(Document doc, List<string> diagnostics)
    {
        try
        {
            var ramps = Models(doc, BuiltInCategory.OST_Ramps)
                .Select(e => new RampRecord(e.UniqueId, e.Name, Id(e.DemolishedPhaseId), Id(e.DesignOption?.Id))).ToList();
            diagnostics.Add($"ramps: {ramps.Count} elements in Ramps");
            return ramps;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            diagnostics.Add($"the ramps couldn't be read ({x.GetType().Name}: {x.Message})");
            return null;
        }
    }

    private static IEnumerable<Element> Models(Document doc, BuiltInCategory c) =>
        new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType().Where(e => !e.ViewSpecific).ToList();

    private static StairCandidate Candidate(Element e) => new(
        e.UniqueId, e.Category?.BuiltInCategory.ToString() ?? "", e.Name,
        e switch
        {
            FamilyInstance { Symbol.Family.IsInPlace: true } => "an in-place family",
            FamilyInstance => "a loadable family",
            DirectShape => "a DirectShape",
            Stairs => "a stair not made of components",
            _ => $"another element ({e.GetType().Name})",
        },
        Id(e.DemolishedPhaseId), Id(e.DesignOption?.Id), BoxOf(e), NestedIn(e), RevitMarks.Values(e),
        // Gordium's own spot and finished grade markers (RevitRead.Mark): points it placed, never a stair (the
        // twelve-unit test building, 2026-11-29: its four spot grades stopped every stair being read)
        GradeMarker: GradeMarkers.Is(e),
        Family: e is FamilyInstance fi ? FamilyOf(fi) : null);

    /// <summary>What a family instance's family says of it (FamilyEvidence); a field Revit refuses is left null.</summary>
    private static FamilyEvidence FamilyOf(FamilyInstance fi)
    {
        // by name: Revit 2027 calls the OmniClass Number CLASSIFICATION_CODE, earlier versions OMNICLASS_CODE
        string? Text(params string[] names)
        {
            foreach (var name in names)
                if (Enum.TryParse<BuiltInParameter>(name, out var p)
                    && fi.Symbol?.get_Parameter(p)?.AsString() is { } t && !string.IsNullOrWhiteSpace(t))
                    return t.Trim();
            return null;
        }
        string? placement = null;
        try { placement = fi.Symbol?.Family?.FamilyPlacementType.ToString(); }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException) { }
        var size = OwnSize(fi, out var read);
        return new FamilyEvidence(fi.Symbol?.Family?.Name, placement, fi.Host?.Category?.BuiltInCategory.ToString(),
                                  Text("OMNICLASS_CODE", "CLASSIFICATION_CODE"), Text("UNIFORMAT_CODE", "ASSEMBLY_CODE"),
                                  size, read && size is null, SubComponents(fi));
    }

    /// <summary>Whether a family instance holds shared nested families (elements of their own: its geometry isn't all of it),
    /// true where Revit refused to say.</summary>
    private static bool SubComponents(FamilyInstance fi)
    {
        try
        {
            return fi.GetSubComponentIds().Count > 0;
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return true;
        }
    }

    /// <summary>A family instance's extent along its own axes: its geometry's points (each solid's edges' points, or its
    /// faces' triangles' where it has no edge, and each mesh's vertices) taken into its own coordinates; null when it has
    /// no solid or mesh (<paramref name="read"/> true), or Revit refused, or a solid or mesh gave no point (false: never
    /// read as nothing solid, review round 4).</summary>
    private static Xyz? OwnSize(FamilyInstance fi, out bool read)
    {
        read = false;
        try
        {
            var t = fi.GetTransform();
            var back = t.Inverse;
            double[] lo = [double.MaxValue, double.MaxValue, double.MaxValue], hi = [double.MinValue, double.MinValue, double.MinValue];
            var any = false;
            var seen = false;                 // a solid with faces or a mesh: something that may be stood on
            void Add(XYZ p)
            {
                var q = back.OfPoint(p);
                double[] v = [q.X, q.Y, q.Z];
                for (var i = 0; i < 3; i++)
                {
                    lo[i] = Math.Min(lo[i], v[i]);
                    hi[i] = Math.Max(hi[i], v[i]);
                }
                any = true;
            }
            void Walk(GeometryElement? g)
            {
                foreach (var o in g ?? Enumerable.Empty<GeometryObject>())
                    switch (o)
                    {
                        // any solid with faces, a surface (an imported CAD's 3D faces: no volume) too: something
                        // may be stood on (review round 2)
                        case Solid s when s.Faces.Size > 0:
                            seen = true;
                            if (s.Edges.Size > 0)
                                foreach (Edge edge in s.Edges)
                                    foreach (var p in edge.Tessellate())
                                        Add(p);
                            else              // a closed face with no edge (a sphere's, an imported body's): its triangles
                                foreach (Face f in s.Faces)
                                    foreach (var p in f.Triangulate().Vertices)
                                        Add(p);
                            break;
                        case Mesh m:
                            seen = true;
                            foreach (var p in m.Vertices)
                                Add(p);
                            break;
                        case GeometryInstance gi:
                            Walk(gi.GetInstanceGeometry());
                            break;
                    }
            }
            var geometry = fi.get_Geometry(Fine);
            Walk(geometry);
            // nothing at Fine: a family may show its solids at Coarse or Medium only (review round 4), so those are read
            // before it is ever nothing solid
            foreach (var level in new[] { ViewDetailLevel.Medium, ViewDetailLevel.Coarse })
                if (!seen && geometry is not null)
                    Walk(fi.get_Geometry(new Options { DetailLevel = level, IncludeNonVisibleObjects = false }));
            read = geometry is not null && (any || !seen);
            return any ? new Xyz(hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]) : null;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The family instances <paramref name="e"/> is nested in, innermost first (<c>FamilyInstance.SuperComponent</c>
    /// to the top), each with its category and box; empty when it isn't nested.</summary>
    private static List<NestHost> NestedIn(Element e)
    {
        var chain = new List<NestHost>();
        var seen = new HashSet<ElementId>();
        for (var up = (e as FamilyInstance)?.SuperComponent; up is not null && seen.Add(up.Id) && chain.Count < 32;
             up = (up as FamilyInstance)?.SuperComponent)
            chain.Add(new NestHost(up.UniqueId, up.Category?.BuiltInCategory.ToString() ?? "", BoxOf(up)));
        return chain;
    }

    private static StairRecord StairOf(Document doc, Stairs s, List<string> diagnostics)
    {
        var type = doc.GetElement(s.GetTypeId());
        var mark = s.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
        var name = string.Join(" ", new[] { type?.Name, mark }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var byComponent = Stairs.IsByComponent(doc, s.Id);
        var record = new StairRecord
        {
            UniqueId = s.UniqueId,
            Name = name.Length > 0 ? name : null,
            IsByComponent = byComponent,
            MultistoryStairsId = Id(s.MultistoryStairsId),
            InstanceMarks = RevitMarks.Values(s),
            PhaseCreated = Id(s.CreatedPhaseId),
            PhaseDemolished = Id(s.DemolishedPhaseId),
            DesignOption = Id(s.DesignOption?.Id),
        };
        if (!byComponent)
            return record;
        string[] Uids(IEnumerable<ElementId> ids) => ids.Select(id => doc.GetElement(id)?.UniqueId).OfType<string>().ToArray();
        var (ownFaces, _) = Faces(s, Fine);
        diagnostics.Add($"stair {s.Id.Value} \"{name}\": base {s.BaseElevation:0.######}, top {s.TopElevation:0.######}, " +
                        $"riser {s.ActualRiserHeight * 12:0.######} in, tread {s.ActualTreadDepth * 12:0.######} in, " +
                        $"risers {s.ActualRisersNumber}, the stair element's own geometry {ownFaces?.Count ?? -1} faces");
        return record with
        {
            BaseElevation = s.BaseElevation,
            ActualRiserHeight = s.ActualRiserHeight,
            ActualTreadDepth = s.ActualTreadDepth,
            Runs = s.GetStairsRuns().Select(id => doc.GetElement(id)).OfType<StairsRun>().Select(r => RunOf(doc, s, r)).ToList(),
            Landings = Uids(s.GetStairsLandings()),
            Supports = Uids(s.GetStairsSupports()),
            Railings = Uids(s.GetAssociatedRailings()),
        };
    }

    /// <summary>A stair sketched the old way (Revit's legacy Stair by Sketch, before Revit 2013): an element in Stairs
    /// that isn't a <c>Stairs</c> (the API's class for component stairs only), nor a family or a DirectShape, and that
    /// Revit says isn't made of components (<c>Stairs.IsByComponent</c> false). Its runs, landings and stringers are
    /// one element's geometry; its numbers are its own parameters (the permit models' 8 sketched stairs, Revit 2027.4:
    /// each a plain <c>Element</c>).</summary>
    private static bool LegacySketched(Document doc, Element e)
    {
        if (e.GetType() != typeof(Element))
            return false;
        try
        {
            return !Stairs.IsByComponent(doc, e.Id);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return false;                                       // not one Revit knows as a stair: a candidate, as before
        }
    }

    /// <summary>A sketched stair as Revit gives it, deciding nothing (<see cref="StairReader"/> reads it): its levels and
    /// offsets, its actual riser count, riser height and tread depth (Revit's own, worked out from its sketch), its own
    /// geometry as one flight's (faces and solids), and everything round it as a component run's
    /// (<see cref="RunOf"/>). Logged enough that a stair not read explains itself.</summary>
    private static StairRecord SketchedStairOf(Document doc, Element e, List<string> diagnostics)
    {
        var words = new List<string>();
        var type = doc.GetElement(e.GetTypeId());
        var mark = e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
        var name = string.Join(" ", new[] { type?.Name, mark }.Where(x => !string.IsNullOrWhiteSpace(x)));
        double? Length(BuiltInParameter p) =>
            e.get_Parameter(p) is { HasValue: true, StorageType: StorageType.Double } x ? x.AsDouble() : null;
        int? Count(BuiltInParameter p) =>
            e.get_Parameter(p) is { HasValue: true, StorageType: StorageType.Integer } x ? x.AsInteger() : null;
        ElementId? IdOf(BuiltInParameter p) =>
            e.get_Parameter(p) is { HasValue: true, StorageType: StorageType.ElementId } x && x.AsElementId() is { } id
            && id != ElementId.InvalidElementId ? id : null;
        var baseLevel = IdOf(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM) is { } b ? doc.GetElement(b) as Level : null;
        var topLevel = IdOf(BuiltInParameter.STAIRS_TOP_LEVEL_PARAM) is { } t ? doc.GetElement(t) as Level : null;
        var baseOffset = Length(BuiltInParameter.STAIRS_BASE_OFFSET);
        var topOffset = Length(BuiltInParameter.STAIRS_TOP_OFFSET);
        double? baseZ = baseLevel is not null && baseOffset is { } bo ? baseLevel.ProjectElevation + bo : null;
        double? topZ = topLevel is not null && topOffset is { } to ? topLevel.ProjectElevation + to : null;
        var risers = Count(BuiltInParameter.STAIRS_ACTUAL_NUM_RISERS);
        var multistory = IdOf(BuiltInParameter.STAIRS_MULTISTORY_TOP_LEVEL_PARAM) is { } m && doc.GetElement(m) is Level ml ? ml : null;
        var (faces, failed) = Faces(e, Fine);
        var box = e.get_BoundingBox(null);
        List<NearbyElement>? near = null;
        if (box is not null)
            near = Near("inside.stair_run.near", doc, e.Id, new Outline(new XYZ(box.Min.X - StairReader.Around, box.Min.Y - StairReader.Around, box.Min.Z - 2),
                                                new XYZ(box.Max.X + StairReader.Around, box.Max.Y + StairReader.Around, box.Max.Z + 1000)), null);

        // its sketch: the model lines depending on it in the stair sketch's categories (the live probe, 2026-12-02: every
        // sketched stair of the permit models gives its run, riser, boundary and landing center lines so)
        var kinds = new Dictionary<BuiltInCategory, string>
        {
            [BuiltInCategory.OST_StairsSketchRunLines] = SketchLine.Run,
            [BuiltInCategory.OST_StairsSketchRiserLines] = SketchLine.Riser,
            [BuiltInCategory.OST_StairsSketchBoundaryLines] = SketchLine.Boundary,
            [BuiltInCategory.OST_StairsSketchLandingCenterLines] = SketchLine.Landing,
        };
        List<SketchLine>? sketch = [];
        try
        {
            foreach (var c in e.GetDependentElements(null).Select(doc.GetElement).OfType<CurveElement>())
                if (c.Category is { } cat && kinds.TryGetValue(cat.BuiltInCategory, out var kind) && c.GeometryCurve is { } curve)
                    sketch.Add(new SketchLine(kind, P(curve.GetEndPoint(0)), P(curve.GetEndPoint(1)), curve is Line));
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            words.Add($"its sketch couldn't be listed ({x.GetType().Name}: {x.Message})");
            sketch = null;
        }
        var nosing = type?.get_Parameter(BuiltInParameter.STAIRS_ATTR_NOSING_LENGTH) is { HasValue: true, StorageType: StorageType.Double } np
            ? np.AsDouble() : (double?)null;
        words.Add($"sketched stair {e.Id.Value} \"{name}\": base {baseLevel?.Name} {baseLevel?.ProjectElevation:0.######} + {baseOffset:0.######}, " +
                  $"top {topLevel?.Name} {topLevel?.ProjectElevation:0.######} + {topOffset:0.######}, multistory top {multistory?.Name ?? "none"}; " +
                  $"risers {risers}, riser {Length(BuiltInParameter.STAIRS_ACTUAL_RISER_HEIGHT) * 12:0.######} in, " +
                  $"tread {Length(BuiltInParameter.STAIRS_ACTUAL_TREAD_DEPTH) * 12:0.######} in, nosing {nosing * 12:0.######} in; its sketch: " +
                  (sketch is null ? "not listed" : string.Join(", ", sketch.GroupBy(l => l.Kind).Select(g => $"{g.Count()} {g.Key}"))) +
                  $"; its geometry: {faces?.Count ?? -1} faces ({faces?.Count(f => !f.Planar) ?? -1} curved), failed {failed}");
        diagnostics.AddRange(words);
        var run = new RunRecord
        {
            UniqueId = e.UniqueId,
            Style = StairReader.LegacySketch,
            BaseElevation = baseZ is null ? null : 0,
            TopElevation = baseZ is { } bz && topZ is { } tz ? tz - bz : null,
            RisersNumber = risers,
            Faces = failed ? null : faces,
            GeometryFailed = failed || faces is null,
            Near = near,
            Diagnostics = words,
        };
        return new StairRecord
        {
            UniqueId = e.UniqueId,
            Name = name.Length > 0 ? name : null,
            IsByComponent = false,
            Sketched = true,
            MultistoryTopLevel = multistory?.Name,
            InstanceMarks = RevitMarks.Values(e),
            PhaseCreated = Id(e.CreatedPhaseId),
            PhaseDemolished = Id(e.DemolishedPhaseId),
            DesignOption = Id(e.DesignOption?.Id),
            BaseElevation = baseZ,
            ActualRiserHeight = Length(BuiltInParameter.STAIRS_ACTUAL_RISER_HEIGHT),
            ActualTreadDepth = Length(BuiltInParameter.STAIRS_ACTUAL_TREAD_DEPTH),
            Runs = [run],
            SketchLines = sketch,
            NosingLength = nosing,
        };
    }

    /// <summary>A run: its own faces, path and numbers, and everything around it (its box widened
    /// <see cref="StairReader.Around"/> in plan, from 2 ft under it up: the landing's depth in front of its first riser
    /// among it), each with its faces, box, phase and option, logged enough that a failing run explains itself.</summary>
    private static RunRecord RunOf(Document doc, Stairs stairs, StairsRun run)
    {
        var words = new List<string>();
        var path = new List<Xyz>();
        try
        {
            var curves = run.GetStairsPath().ToList();
            if (curves.Count > 0)
            {
                path.Add(P(curves[0].GetEndPoint(0)));
                path.AddRange(curves.Select(c => P(c.GetEndPoint(1))));
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException x)
        {
            words.Add($"no path: {x.Message}");
        }
        var (faces, failed) = Faces(run, Fine);
        var box = run.get_BoundingBox(null);
        List<NearbyElement>? near = null;
        if (box is not null)
            near = Near("inside.stair_run.near", doc, run.Id, new Outline(new XYZ(box.Min.X - StairReader.Around, box.Min.Y - StairReader.Around, box.Min.Z - 2),
                                                  new XYZ(box.Max.X + StairReader.Around, box.Max.Y + StairReader.Around, box.Max.Z + 1000)), null);
        var up = faces?.Count(f => f.Planar && f.Normal.Z > 1 - 1e-6) ?? -1;
        words.Add($"run {run.Id.Value} {run.StairsRunStyle}: base {run.BaseElevation:0.######}, top {run.TopElevation:0.######} (relative), " +
                  $"risers {run.ActualRisersNumber}, treads {run.ActualTreadsNumber}, begins/ends with riser {run.BeginsWithRiser}/{run.EndsWithRiser}, " +
                  $"width {run.ActualRunWidth * 12:0.######} in; path {string.Join(" ", path.Select(p => $"({p.X:0.####},{p.Y:0.####},{p.Z:0.####})"))}");
        words.Add($"its geometry: {faces?.Count ?? -1} faces ({up} facing up, {faces?.Count(f => !f.Planar) ?? -1} curved), failed {failed}; " +
                  $"box {box?.Min.X:0.###},{box?.Min.Y:0.###},{box?.Min.Z:0.###} to {box?.Max.X:0.###},{box?.Max.Y:0.###},{box?.Max.Z:0.###}");
        words.Add("tread tops (z, internal): " + string.Join(" ", (faces ?? []).Where(f => f.Planar && f.Normal.Z > 1 - 1e-6)
            .Select(f => f.Points.Count == 0 ? "?" : $"{f.Points.Average(p => p.Z):0.######}").Distinct()));
        words.Add($"around it: {near?.Count.ToString(CultureInfo.InvariantCulture) ?? "not looked for"} elements: " +
                  string.Join(", ", (near ?? []).Select(e => $"{e.BuiltInCategory.Replace("OST_", "")} {e.Name} ({e.Faces?.Count ?? -1} faces)")));
        return new RunRecord
        {
            UniqueId = run.UniqueId,
            Style = run.StairsRunStyle.ToString(),
            BaseElevation = run.BaseElevation,
            TopElevation = run.TopElevation,
            RisersNumber = run.ActualRisersNumber,
            TreadsNumber = run.ActualTreadsNumber,
            BeginsWithRiser = run.BeginsWithRiser,
            EndsWithRiser = run.EndsWithRiser,
            Path = path,
            Faces = failed ? null : faces,
            GeometryFailed = failed || faces is null,
            Near = near,
            Diagnostics = words,
        };
    }

    private static string? Id(ElementId? id) =>
        id is null || id == ElementId.InvalidElementId ? null : id.Value.ToString(CultureInfo.InvariantCulture);

    // ---- railings (step 5) -------------------------------------------------------------------------------------

    /// <summary>Every <c>Railing</c> (not view-specific), with its path, base, host, type marks, its parts (itself, its
    /// top rail, its handrails) each as its solids' faces, and what is around it. Null when they couldn't be read.</summary>
    private static List<RailingRecord>? RailingsOf(Document doc, List<string> diagnostics)
    {
        try
        {
            var list = Models(doc, BuiltInCategory.OST_StairsRailing).OfType<Railing>().Select(r => RailingOf(doc, r)).ToList();
            diagnostics.Add($"railings: {list.Count}");
            return list;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            diagnostics.Add($"the railings couldn't be read ({x.GetType().Name}: {x.Message})");
            return null;
        }
    }

    private static RailingRecord RailingOf(Document doc, Railing r)
    {
        var words = new List<string>();
        var type = doc.GetElement(r.GetTypeId());
        var path = new List<PathCurve>();
        try
        {
            foreach (var c in r.GetPath())
                path.Add(new PathCurve(P(c.GetEndPoint(0)), P(c.GetEndPoint(1)), c is Line));
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException x)
        {
            words.Add($"no path: {x.Message}");
        }
        var levelId = r.get_Parameter(BuiltInParameter.STAIRS_RAILING_BASE_LEVEL_PARAM)?.AsElementId();
        var level = (levelId is null ? null : doc.GetElement(levelId) as Level) ?? doc.GetElement(r.LevelId) as Level;
        var offsetParam = r.get_Parameter(BuiltInParameter.STAIRS_RAILING_HEIGHT_OFFSET);
        double? offset = offsetParam is { HasValue: true, StorageType: StorageType.Double } ? offsetParam.AsDouble() : null;
        var elements = new List<(Element E, RailingPartKind Kind)> { (r, RailingPartKind.Railing) };
        if (r.TopRail != ElementId.InvalidElementId && doc.GetElement(r.TopRail) is { } top)
            elements.Add((top, RailingPartKind.TopRail));
        foreach (var id in r.GetHandRails())
            if (doc.GetElement(id) is { } h)
                elements.Add((h, RailingPartKind.Handrail));
        var parts = new List<RailingPart>();
        var boxes = new List<BoundingBoxXYZ>();
        foreach (var (e, kind) in elements)
        {
            var (solids, failed) = Solids(e, Fine);
            parts.Add(new RailingPart(e.UniqueId, kind, failed ? null : solids, failed || solids is null));
            var box = e.get_BoundingBox(null);
            if (box is not null)
                boxes.Add(box);
            var pts = (solids ?? []).SelectMany(s => s).SelectMany(f => f.Points).ToList();
            words.Add($"{kind} {e.Id.Value} {e.Category?.BuiltInCategory}: {solids?.Count ?? -1} solids " +
                      $"({string.Join(",", (solids ?? []).Select(s => s.Count))} faces, {(solids ?? []).Sum(s => s.Count(f => !f.Planar))} curved), failed {failed}" +
                      (pts.Count == 0 ? "" : $"; x {pts.Min(p => p.X):0.####}..{pts.Max(p => p.X):0.####}, y {pts.Min(p => p.Y):0.####}..{pts.Max(p => p.Y):0.####}, " +
                                             $"z {pts.Min(p => p.Z):0.####}..{pts.Max(p => p.Z):0.####}"));
            foreach (var s in (solids ?? []).Take(40))
            {
                var sp = s.SelectMany(f => f.Points).ToList();
                if (sp.Count > 0)
                    words.Add($"  solid: x {sp.Min(p => p.X):0.#####}..{sp.Max(p => p.X):0.#####}, y {sp.Min(p => p.Y):0.#####}..{sp.Max(p => p.Y):0.#####}, " +
                              $"z {sp.Min(p => p.Z):0.#####}..{sp.Max(p => p.Z):0.#####}, {s.Count} faces");
            }
        }
        List<NearbyElement>? near = null;
        if (boxes.Count > 0)
        {
            near = Near("inside.railing.near", doc, r.Id, new Outline(new XYZ(boxes.Min(b => b.Min.X) - 2, boxes.Min(b => b.Min.Y) - 2, boxes.Min(b => b.Min.Z) - 2),
                                                new XYZ(boxes.Max(b => b.Max.X) + 2, boxes.Max(b => b.Max.Y) + 2, boxes.Max(b => b.Max.Z) + 2)), null)
                ?.Where(e => !elements.Any(x => x.E.UniqueId == e.UniqueId)).ToList();
        }
        var host = r.HasHost ? doc.GetElement(r.HostId) : null;
        var mark = r.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
        var name = string.Join(" ", new[] { type?.Name, mark }.Where(x => !string.IsNullOrWhiteSpace(x)));
        words.Insert(0, $"railing {r.Id.Value} \"{name}\": host {host?.Category?.BuiltInCategory} {host?.Id.Value}, base level {level?.Name} " +
                        $"{level?.ProjectElevation:0.######}, base offset {offset:0.######}; path " +
                        string.Join(" ", path.Select(c => $"({c.Start.X:0.####},{c.Start.Y:0.####},{c.Start.Z:0.####})-({c.End.X:0.####},{c.End.Y:0.####},{c.End.Z:0.####}){(c.IsLine ? "" : " curved")}")) +
                        $"; around it {near?.Count.ToString(CultureInfo.InvariantCulture) ?? "not looked for"}: " +
                        string.Join(", ", (near ?? []).Select(e => $"{e.BuiltInCategory.Replace("OST_", "")} {e.Name}")));
        return new RailingRecord
        {
            UniqueId = r.UniqueId,
            Name = name.Length > 0 ? name : null,
            Host = host?.UniqueId,
            PhaseDemolished = Id(r.DemolishedPhaseId),
            DesignOption = Id(r.DesignOption?.Id),
            Path = path,
            BaseLevelElevation = level?.ProjectElevation,
            BaseOffset = offset,
            TypeMarks = type is null ? new Dictionary<Guid, MarkValue>() : RevitMarks.Values(type),
            InstanceMarks = RevitMarks.Values(r),
            Parts = parts,
            Near = near,
            Diagnostics = words,
        };
    }

    /// <summary>Each solid of the element's geometry (a family's instance geometry included) as its faces, solids with
    /// no face (Revit's empty ones) left out; and whether anything couldn't be read as faces (a mesh, a throw, or a face Revit gives no edges or
    /// triangles for).</summary>
    private static (List<IReadOnlyList<SurfaceRecord>>? Solids, bool Failed) Solids(Element e, Options options)
    {
        var solids = new List<IReadOnlyList<SurfaceRecord>>();
        var failed = false;
        void Walk(GeometryElement g)
        {
            foreach (var o in g)
            {
                switch (o)
                {
                    case Solid s when s.Faces.Size > 0:
                        var read = s.Faces.Cast<Face>().Select(Surface).ToList();
                        if (read.Any(f => f is null))
                            failed = true;               // a face Revit can't give: the element's geometry failed
                        else
                            solids.Add(read.Select(f => f!).ToList());
                        break;
                    case GeometryInstance gi when gi.GetInstanceGeometry() is { } inner:
                        Walk(inner);
                        break;
                    case Mesh:
                        failed = true;
                        break;
                }
            }
        }
        try
        {
            if (e.get_Geometry(options) is { } g)
                Walk(g);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return (null, true);
        }
        return (solids, failed);
    }

    // ---- enclosed areas and links -------------------------------------------------------------------------------

    /// <summary>Every enclosed area (<c>PlanCircuit</c>) on every level for the phase checked (RevitPhases); null when Revit couldn't
    /// give one level's (then no room can be read). Revit works out a level's plan topology only in a document it can
    /// change ("Accessing plan topology requires that document is modifiable", the API's own remark): a level never
    /// worked out yet (one with nothing on it: trial run 2, 2026-11-20) threw in a read-only moment. So it is read
    /// inside a transaction that is rolled back, changing nothing in the model.</summary>
    private static List<EnclosedArea>? Areas(Document doc, Phase phase, List<string> diagnostics)
    {
        Transaction? t = null;
        if (!doc.IsModifiable && !doc.IsReadOnly)
        {
            t = new Transaction(doc, ResultRows.AreasTransaction);
            t.Start();
        }
        try
        {
            var areas = new List<EnclosedArea>();
            // every collector listed before the model changes (an outline places a Room for the moment: a live
            // iterator then throws, "changes made to the Element table", the Children's Odyssey read, 2026-11-21)
            foreach (var level in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList())
            {
                PlanTopology topology;
                try
                {
                    topology = ReadSteps.Time("inside.enclosed_areas.topology", () => doc.get_PlanTopology(level, phase));
                }
                catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException)
                {
                    diagnostics.Add($"enclosed areas on {level.Name}: Revit refused ({x.GetType().Name}: {x.Message}), modifiable {doc.IsModifiable}");
                    return null;
                }
                if (topology?.Circuits is not { } circuits)
                {
                    diagnostics.Add($"enclosed areas on {level.Name}: Revit gave no {(topology is null ? "plan topology" : "circuits")}");
                    return null;
                }
                var before = areas.Count;
                // first every circuit of the level read, the model unchanged
                var listed = circuits.Cast<PlanCircuit>().ToList();
                foreach (var c in listed)
                {
                    // Revit refuses a point inside a degenerate circuit (a sliver between overlapping walls: the
                    // Children's Odyssey model, 2026-11-20): the area is kept with no point, never dropped
                    Xyz? point = null;
                    try
                    {
                        var inside = c.GetPointInside();
                        point = new Xyz(inside.U, inside.V, level.ProjectElevation);
                    }
                    catch (Autodesk.Revit.Exceptions.InvalidOperationException)
                    {
                    }
                    areas.Add(new EnclosedArea(level.Name, c.Area, c.IsRoomLocated, point, level.UniqueId));
                }
                // then each one with no Room outlined: all of the level's at once (a Room placed in each, one
                // regeneration, rolled back: Snowdon Towers spent 10.8 of its 11.3 s of outlines regenerating once per
                // Room), else, when Revit refuses any of it, one sub-transaction each as before; the circuit taken
                // afresh from the level's topology each time (by its place in the list, its area checked), never one
                // held across a change
                var wanted = Enumerable.Range(0, listed.Count).Where(k => !areas[before + k].HasRoom).ToList();
                var together = wanted.Count == 0 ? null
                    : ReadSteps.Time("inside.enclosed_areas.outlines_together",
                                     () => OutlinesTogether(doc, phase, level, wanted.Select(k => (k, areas[before + k].Area)).ToList()));
                if (wanted.Count > 0)
                    ReadSteps.Count(together is null ? "inside.enclosed_areas.levels_one_by_one" : "inside.enclosed_areas.levels_together");
                foreach (var k in wanted)
                {
                    List<string> by;
                    using (ReadSteps.Step("inside.enclosed_areas.outline"))
                        areas[before + k] = areas[before + k] with
                        {
                            Outline = together is not null ? Outlined(together[k], out by) : OutlineOf(doc, phase, level, k, areas[before + k].Area, out by),
                        };
                    // an area Revit gives no point in (a sliver) is located by what bounds it, for the log
                    if (areas[before + k].PointInside is null)
                        diagnostics.Add($"enclosed area {k} on {level.Name} ({areas[before + k].Area:0.####} sq ft, no point inside): " +
                                        (by.Count > 0 ? "bounded by " + string.Join(", ", by) : "Revit gave no boundary for a Room in it") +
                                        (areas[before + k].Outline is { } o ? "; outline " + string.Join(" ", o.Select(q => $"({q.X:0.####},{q.Y:0.####})")) : ""));
                }
                diagnostics.Add($"enclosed areas on {level.Name}: {areas.Count - before} " +
                                $"({areas.Skip(before).Count(a => !a.HasRoom)} with no Room: " +
                                string.Join(", ", areas.Skip(before).Where(a => !a.HasRoom)
                                    .Select(a => a.PointInside is { } p
                                        ? $"{a.Area:0.#} sq ft at ({p.X:0.##}, {p.Y:0.##}) internal"
                                        : $"{a.Area:0.#} sq ft, no point inside")) + ")");
            }
            return areas;
        }
        finally
        {
            if (t is not null)
            {
                using (ReadSteps.Step("inside.enclosed_areas.rollback"))
                    t.RollBack();
                t.Dispose();
            }
        }
    }

    private static List<Xyz>? Outlined((List<Xyz>? Outline, List<string> By) one, out List<string> by)
    {
        by = one.By;
        return one.Outline;
    }

    /// <summary>Each of the level's enclosed areas <paramref name="wanted"/> (its place in the level's circuits and its
    /// area) outlined as <see cref="OutlineOf"/> does, all in one <c>SubTransaction</c> always rolled back: every
    /// circuit checked against the topology before anything changes, a Room placed in each that passes, one
    /// regeneration, then each Room's boundary read. A Room never bounds another, so each outline is the one its Room
    /// alone gives. A circuit Revit refuses a Room in gets no outline, as alone. Null when the document can't be
    /// changed for the moment or Revit refuses anything else: then each is outlined alone (<see cref="OutlineOf"/>),
    /// as before.</summary>
    private static Dictionary<int, (List<Xyz>? Outline, List<string> By)>? OutlinesTogether(Document doc, Phase phase, Level level,
                                                                                         List<(int Index, double Area)> wanted)
    {
        if (!doc.IsModifiable)
            return null;
        var result = new Dictionary<int, (List<Xyz>? Outline, List<string> By)>();
        using var st = new SubTransaction(doc);
        try
        {
            var fresh = doc.get_PlanTopology(level, phase)?.Circuits?.Cast<PlanCircuit>().ToList();
            // every check first, on the topology as it is (each OutlineOf checks it with no Room of its own placed)
            var place = new List<(int Index, PlanCircuit Circuit)>();
            foreach (var (index, area) in wanted)
            {
                if (fresh is null || index >= fresh.Count || Math.Abs(fresh[index].Area - area) > 1e-9 || fresh[index].IsRoomLocated)
                    result[index] = (null, []);                  // not the same circuit: never outlined on a guess
                else
                    place.Add((index, fresh[index]));
            }
            if (place.Count == 0)
                return result;
            st.Start();
            var rooms = new List<(int Index, Room Room)>();
            foreach (var (index, circuit) in place)
            {
                var room = doc.Create.NewRoom(phase);
                try
                {
                    doc.Create.NewRoom(room, circuit);
                }
                catch (Exception x) when (x is Autodesk.Revit.Exceptions.ArgumentException or Autodesk.Revit.Exceptions.InvalidOperationException)
                {
                    // Revit refuses a Room in this circuit (a sliver: "could not find a point within this circuit"; a
                    // level with no plan view: "cannot find view for the room"), as it refuses it alone: no outline,
                    // nothing bounding it read, as OutlineOf gives; the Room left unplaced bounds nothing
                    result[index] = (null, []);
                    continue;
                }
                rooms.Add((index, room));
            }
            if (rooms.Count == 0)
                return result;
            doc.Regenerate();
            foreach (var (index, room) in rooms)
            {
                var loops = room.GetBoundarySegments(new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish });
                var by = (loops ?? []).SelectMany(l => l).Select(s => doc.GetElement(s.ElementId)).OfType<Element>()
                    .Select(e => $"{e.Category?.Name} {e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? e.Id.Value.ToString(CultureInfo.InvariantCulture)}")
                    .Distinct().ToList();
                result[index] = loops is null || loops.Count == 0 || loops.Any(l => l.Any(s => s.GetCurve() is not Line))
                    ? (null, by)
                    : (loops.OrderByDescending(LoopArea).First().Select(s => P(s.GetCurve().GetEndPoint(0))).ToList(), by);
            }
            return result;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return null;                                         // each outlined alone, as before
        }
        finally
        {
            if (st.HasStarted() && !st.HasEnded())
                st.RollBack();
        }
    }

    private static double LoopArea(IList<BoundarySegment> l)
    {
        var p = l.Select(s => s.GetCurve().GetEndPoint(0)).ToList();
        return Math.Abs(p.Select((a, i) => a.X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * a.Y).Sum()) / 2;
    }

    /// <summary>An enclosed area's outline: a Room placed in it for the moment (<c>NewRoom(phase)</c>, then
    /// <c>NewRoom(room, circuit)</c>) inside a <c>SubTransaction</c> that is always rolled back, its outer boundary loop at
    /// the finished faces (the loop of largest area), each segment's start. Null when the document can't be changed for
    /// the moment, Revit refuses, or a segment is curved: the reader then never calls a door's far side on that level
    /// outside (escape routes, section 10).</summary>
    private static List<Xyz>? OutlineOf(Document doc, Phase phase, Level level, int index, double area, out List<string> by)
    {
        by = [];
        if (!doc.IsModifiable)
            return null;
        using var st = new SubTransaction(doc);
        try
        {
            var fresh = doc.get_PlanTopology(level, phase)?.Circuits?.Cast<PlanCircuit>().ToList();
            if (fresh is null || index >= fresh.Count || Math.Abs(fresh[index].Area - area) > 1e-9 || fresh[index].IsRoomLocated)
                return null;                                     // not the same circuit: never outlined on a guess
            var circuit = fresh[index];
            st.Start();
            var room = doc.Create.NewRoom(phase);
            doc.Create.NewRoom(room, circuit);
            doc.Regenerate();
            var loops = room.GetBoundarySegments(new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish });
            by = (loops ?? []).SelectMany(l => l).Select(s => doc.GetElement(s.ElementId)).OfType<Element>()
                .Select(e => $"{e.Category?.Name} {e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? e.Id.Value.ToString(CultureInfo.InvariantCulture)}")
                .Distinct().ToList();
            if (loops is null || loops.Count == 0 || loops.Any(l => l.Any(s => s.GetCurve() is not Line)))
                return null;
            static double Area(IList<BoundarySegment> l)
            {
                var p = l.Select(s => s.GetCurve().GetEndPoint(0)).ToList();
                return Math.Abs(p.Select((a, i) => a.X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * a.Y).Sum()) / 2;
            }
            return loops.OrderByDescending(Area).First().Select(s => P(s.GetCurve().GetEndPoint(0))).ToList();
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return null;
        }
        finally
        {
            if (st.HasStarted() && !st.HasEnded())
                st.RollBack();
        }
    }

    /// <summary>The model with the grounds, the linked models and the coordination models read (no other inside
    /// record), for a site read with no inside read beside it (Record scenes, a real site): each spot grade marker's height
    /// is taken from the ground under it (SiteReader.MarkerHeights, GOD-218).</summary>
    internal static RevitModel WithGround(Document doc, RevitModel model)
    {
        var said = new List<string>();
        return model with { Interior = new InteriorRecords { Grounds = GroundsOf(doc, said), Links = Links(doc), CoordinationModels = CoordinationModels(doc, said) } };
    }

    internal static List<InteriorLink> Links(Document doc)
    {
        var links = new List<InteriorLink>();
        foreach (var li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().ToList())
        {
            var type = doc.GetElement(li.GetTypeId()) as RevitLinkType;
            var linked = li.GetLinkDocument();
            var loaded = linked is not null && type?.GetLinkedFileStatus() == LinkedFileStatus.Loaded;
            var box = li.get_BoundingBox(null);
            int Count(params BuiltInCategory[] cats) => linked is null ? 0
                : cats.Sum(c => new FilteredElementCollector(linked).OfCategory(c).WhereElementIsNotElementType().GetElementCount());
            links.Add(new InteriorLink(li.UniqueId, li.Name, loaded,
                                       box is null ? null : new RevitBox(P(box.Min), P(box.Max), box.Transform is { } bt ? T(bt) : null),
                                       Count(BuiltInCategory.OST_Rooms), Count(BuiltInCategory.OST_Windows, BuiltInCategory.OST_Doors),
                                       linked is not null && new FilteredElementCollector(linked).OfClass(typeof(RevitLinkInstance)).GetElementCount() > 0,
                                       Count(BuiltInCategory.OST_Stairs, BuiltInCategory.OST_StairsRailing, BuiltInCategory.OST_GenericModel),
                                       Count(BuiltInCategory.OST_Ramps)));
        }
        return links;
    }

    // ---- a room -------------------------------------------------------------------------------------------------

    private static RoomRecord RoomOf(Document doc, Room room)
    {
        var level = room.Level;
        IList<IList<BoundarySegment>>? loops = null;
        try
        {
            ReadSteps.Count("inside.room.boundary_calls");
            using var timed = ReadSteps.Step("inside.room.boundary");
            loops = room.GetBoundarySegments(new SpatialElementBoundaryOptions
            {
                SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
            });
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
        }
        var boundary = loops?.Select(loop => (IReadOnlyList<BoundarySegmentRecord>)loop.Select(s =>
        {
            var c = s.GetCurve();
            var by = s.ElementId == ElementId.InvalidElementId || s.LinkElementId != ElementId.InvalidElementId
                ? null : doc.GetElement(s.ElementId)?.UniqueId;
            return new BoundarySegmentRecord(P(c.GetEndPoint(0)), P(c.GetEndPoint(1)), c is Line, by);
        }).ToList()).ToList();
        double? elevation = level?.ProjectElevation;
        double? offset = room.Location is null ? null : room.BaseOffset;
        var record = new RoomRecord
        {
            UniqueId = room.UniqueId,
            Level = level?.Name,
            LevelId = level?.UniqueId,
            LevelElevation = elevation,
            BaseOffset = offset,
            Boundary = boundary,
            UnboundedHeight = room.UnboundedHeight,
            Phase = room.get_Parameter(BuiltInParameter.ROOM_PHASE_ID)?.AsElementId() is { } ph && ph != ElementId.InvalidElementId
                ? doc.GetElement(ph)?.UniqueId : null,
            Option = room.DesignOption?.UniqueId,
        };
        if (boundary is not { Count: > 0 } || elevation is null || offset is null || loops is null)
            return record;
        var floor = elevation.Value + offset.Value;
        // every loop's extent (Revit doesn't promise the outer loop first: a room round a column has two)
        var xs = loops.SelectMany(l => l).SelectMany(s => new[] { s.GetCurve().GetEndPoint(0), s.GetCurve().GetEndPoint(1) }).ToList();
        double x0 = xs.Min(p => p.X), y0 = xs.Min(p => p.Y), x1 = xs.Max(p => p.X), y1 = xs.Max(p => p.Y);
        return record with
        {
            Inside = ReadSteps.Time("inside.room.inside", () => Inside(doc, room, loops, floor, level!)),
            Under = ReadSteps.Time("inside.room.under", () => Near("inside.under", doc, room.Id,
                new Outline(new XYZ(x0, y0, floor - InteriorReader.SlabBand), new XYZ(x1, y1, floor + InteriorReader.SlabBand)),
                [BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation])),
            Over = ReadSteps.Time("inside.room.over", () => Near("inside.over", doc, room.Id, new Outline(new XYZ(x0, y0, floor), new XYZ(x1, y1, floor + 1000)), null,
                ReadSteps.Time("inside.room.band_solid", () => Band(x0, y0, x1, y1, floor)))),
        };
    }

    /// <summary>A solid's bounding box in model coordinates (its 8 corners through the box's own transform), grown by
    /// <paramref name="pad"/> feet on every side.</summary>
    private static Outline Padded(Solid solid, double pad)
    {
        var box = solid.GetBoundingBox();
        var corners = (from x in new[] { box.Min.X, box.Max.X }
                       from y in new[] { box.Min.Y, box.Max.Y }
                       from z in new[] { box.Min.Z, box.Max.Z }
                       select box.Transform.OfPoint(new XYZ(x, y, z))).ToList();
        return new Outline(new XYZ(corners.Min(p => p.X) - pad, corners.Min(p => p.Y) - pad, corners.Min(p => p.Z) - pad),
                           new XYZ(corners.Max(p => p.X) + pad, corners.Max(p => p.Y) + pad, corners.Max(p => p.Z) + pad));
    }

    /// <summary>What crosses the room's plan from just above its floor to just below its level's room computation
    /// height (<c>LEVEL_ROOM_COMPUTATION_HEIGHT</c>, where Revit works out room outlines): every outline loop extruded,
    /// and each element whose solid meets it (<c>ElementIntersectsSolidFilter</c>, after the quick padded-box filter that
    /// only narrows what it is run on). Null when it can't be looked for.</summary>
    private static List<NearbyElement>? Inside(Document doc, Room room, IList<IList<BoundarySegment>> loops, double floor, Level level)
    {
        try
        {
            var height = level.get_Parameter(BuiltInParameter.LEVEL_ROOM_COMPUTATION_HEIGHT)?.AsDouble() ?? 4.0;
            var top = Math.Max(height - Sixteenth, 2 * Sixteenth);
            var profile = new List<CurveLoop>();
            var lift = Transform.CreateTranslation(new XYZ(0, 0, floor + Sixteenth - loops[0][0].GetCurve().GetEndPoint(0).Z));
            foreach (var loop in loops)
            {
                var curveLoop = new CurveLoop();
                foreach (var s in loop)
                    curveLoop.Append(s.GetCurve().CreateTransformed(lift));
                profile.Add(curveLoop);
            }
            var solid = GeometryCreationUtilities.CreateExtrusionGeometry(profile, XYZ.BasisZ, top - Sixteenth);
            // Revit's quick box filter first, then the exact solid test: an element whose solid meets the room's solid
            // has a bounding box that meets the solid's box, so the box (padded by a foot) only passes extra candidates
            // the solid test then drops. The list is the same; the slow test runs on a room's neighbours, not on every
            // element of the model (Snowdon Towers: 300 of its 408 s of reading went here, read_steps 2026-11-22).
            var hits = Collect(doc, Padded(solid, 1.0), new ElementIntersectsSolidFilter(solid))
                .Where(e => e.Id != room.Id)
                .Select(e => new NearbyElement(e.UniqueId, Category(e), e.Name, (e as FamilyInstance)?.Host?.UniqueId,
                                               PhaseDemolished: Id(e.DemolishedPhaseId), DesignOption: Id(e.DesignOption?.Id))
                             { GradeMarker = GradeMarkers.Is(e) })
                .ToList();
            ReadSteps.Count("inside.room.inside_hits", hits.Count);
            ReadSteps.Max("inside.room.inside_hits_per_room", hits.Count);
            return hits;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The room's band (escape routes, section 10): a slab over the room's box from 1/16 in above its floor
    /// to 80 in up (<see cref="RouteReader.Headroom"/>); null when Revit can't make it.</summary>
    private static Solid? Band(double x0, double y0, double x1, double y1, double floor)
    {
        try
        {
            var z = floor + Sixteenth;
            var loop = CurveLoop.Create(new List<Curve>
            {
                Line.CreateBound(new XYZ(x0, y0, z), new XYZ(x1, y0, z)), Line.CreateBound(new XYZ(x1, y0, z), new XYZ(x1, y1, z)),
                Line.CreateBound(new XYZ(x1, y1, z), new XYZ(x0, y1, z)), Line.CreateBound(new XYZ(x0, y1, z), new XYZ(x0, y0, z)),
            });
            return GeometryCreationUtilities.CreateExtrusionGeometry([loop], XYZ.BasisZ, RouteReader.Headroom - Sixteenth);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A solid that isn't closed: no volume, or an edge with no second face (as <c>RevitRead</c>'s edges are
    /// read, <c>Edge.GetFace(1)</c>; round 5); an edge that can't be asked counts as open.</summary>
    internal static bool Open(Solid s)
    {
        if (s.Volume <= 1e-12)
            return true;
        try
        {
            foreach (Edge edge in s.Edges)
                if (edge.GetFace(1) is null)
                    return true;
            return false;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return true;
        }
    }

    /// <summary>What of the element lies in the band: each of its solids (a family's instance geometry included)
    /// intersected with it, the result's faces; failed when Revit refuses, the element holds a mesh, an instance with no
    /// geometry or a kind not read, or a face of the result can't be read; and how many open shells (see
    /// <see cref="Open"/>: no volume, or an edge with one face) reach the band. The element's geometry is walked once per
    /// read (<see cref="BandPieces"/>, kept by <see cref="BandPiecesKept"/>); only what depends on the band (each solid's
    /// intersection, each open shell's box against the band's) is worked out per band, piece by piece in the walk's
    /// order, so the result, its counts and where a throw stops it are the walk's own.</summary>
    private static (List<SurfaceRecord> Faces, bool Failed, int OpenShells) InBand(Element e, Solid band, BandBoxes boxes, Options options)
    {
        var faces = new List<SurfaceRecord>();
        var failed = false;
        var open = 0;
        var (bandMin, bandMax, bandAround) = boxes;
        var pieces = BandPiecesKept.Get(GeometryKey.Of(e, options), () => BandPieces(e, options));
        try
        {
            foreach (var piece in pieces)
            {
                switch (piece)
                {
                    case BandPiece.OpenShell { Corners: var corners }:
                        // an open shell, which can't be cut: counted unless its box lies wholly outside the band
                        if (corners.Max(c => c.X) < bandMin.X || corners.Min(c => c.X) > bandMax.X
                            || corners.Max(c => c.Y) < bandMin.Y || corners.Min(c => c.Y) > bandMax.Y
                            || corners.Max(c => c.Z) < bandMin.Z || corners.Min(c => c.Z) > bandMax.Z)
                            break;
                        open++;
                        ReadSteps.Count("inside.open_shells");
                        break;
                    case BandPiece.Body { Box: { } box } when box.ApartFrom(bandAround, CutMargin):
                        // a solid whose box lies more than a foot from the band's: none of it is in the band, and its
                        // cut is empty (on every trial model: 76,772 of Snowdon's 94,187 cuts, every one empty); skipped
                        ReadSteps.Count("inside.boolean_ops_skipped");
                        break;
                    case BandPiece.Body { Solid: var s }:
                        ReadSteps.Count("inside.boolean_ops");
                        Solid? cut;
                        using (ReadSteps.Step("inside.boolean_op"))
                            cut = BooleanOperationsUtils.ExecuteBooleanOperation(s, band, BooleanOperationsType.Intersect);
                        if (cut is null)
                            break;                               // none of it in the band
                        foreach (Face f in cut.Faces)
                            if (Surface(f) is { } face)
                                faces.Add(face);
                            else
                                failed = true;
                        break;
                    case BandPiece.Unread:
                        failed = true;                           // a mesh, an instance with no geometry, or a kind not read
                        break;
                    case BandPiece.Threw { Exception: var x }:
                        x.Throw();                               // where the walk threw: thrown here, as it was
                        break;
                }
            }
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                       or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return ([], true, 0);
        }
        return (faces, failed, open);
    }

    /// <summary>The band's box as <see cref="InBand"/> tests against it: its two corners through the box's transform
    /// (an open shell's test) and the box round all 8 (a solid's), worked out once per band, not once per element.</summary>
    private sealed record BandBoxes(XYZ Min, XYZ Max, Box3 Around)
    {
        internal static BandBoxes Of(Solid band)
        {
            var b = band.GetBoundingBox();
            return new(b.Transform.OfPoint(b.Min), b.Transform.OfPoint(b.Max), Box3.Turned(P(b.Min), P(b.Max), T(b.Transform)));
        }
    }

    /// <summary>A piece of an element's geometry as <see cref="InBand"/> uses it, in its walk's order: an open shell's
    /// box corners, a closed solid to cut, something that can't be read, or where the walk threw.</summary>
    private abstract record BandPiece
    {
        internal sealed record OpenShell(IReadOnlyList<XYZ> Corners) : BandPiece;

        /// <summary>A closed solid, and its box in model coordinates (null when Revit gave none: then always cut).</summary>
        internal sealed record Body(Solid Solid, Box3? Box) : BandPiece;

        internal sealed record Unread : BandPiece;

        internal sealed record Threw(ExceptionDispatchInfo Exception) : BandPiece;
    }

    /// <summary>The element's geometry walked for <see cref="InBand"/> (none of it depends on the band), kept by
    /// element and geometry options while <see cref="Read"/>'s scope is open, as <see cref="FacesKept"/>.</summary>
    private static readonly ReadMemo<GeometryKey, List<BandPiece>> BandPiecesKept = new();

    /// <summary>The element's geometry walked once, every kind of geometry with its own branch (nothing dropped by
    /// default, review round 4), each piece in order; a throw anywhere (<c>get_Geometry</c>, a solid's box, an
    /// instance's geometry) ends the walk with that throw as its last piece, thrown again where <see cref="InBand"/>
    /// reaches it, as the walk itself would have thrown there.</summary>
    private static List<BandPiece> BandPieces(Element e, Options options)
    {
        var pieces = new List<BandPiece>();
        void Walk(GeometryElement g)
        {
            foreach (var o in g)
            {
                switch (o)
                {
                    case Solid { Faces.Size: 0 }:
                        break;                                   // an empty solid: nothing drawn
                    case Solid s when Open(s):
                        // an open shell (imported surfaces, a DirectShape from an open Brep: no volume, or an edge with
                        // one face), which can't be cut: its box's corners, for each band
                        var sb = s.GetBoundingBox();
                        pieces.Add(new BandPiece.OpenShell(new[] { sb.Min, sb.Max, new XYZ(sb.Min.X, sb.Max.Y, sb.Min.Z), new XYZ(sb.Max.X, sb.Min.Y, sb.Max.Z) }
                            .Select(sb.Transform.OfPoint).ToList()));
                        break;
                    case Solid s:
                        pieces.Add(new BandPiece.Body(s, BoxOf(s)));
                        break;
                    case GeometryInstance gi:
                        if (gi.GetInstanceGeometry() is { } inner)
                            Walk(inner);
                        else
                            pieces.Add(new BandPiece.Unread());  // an instance with no geometry to read
                        break;
                    case GeometryElement nested:
                        Walk(nested);
                        break;
                    case Curve or PolyLine or Autodesk.Revit.DB.Point:
                        break;                                   // lines and points: no body to stand in the way
                    default:
                        pieces.Add(new BandPiece.Unread());      // a mesh, or a kind not read
                        break;
                }
            }
        }
        try
        {
            if (e.get_Geometry(options) is { } g)
                Walk(g);
        }
        catch (Exception x)
        {
            // any throw, of any kind, kept where the walk reached it: InBand throws it there (Revit's refusals then
            // read as failed, anything else thrown on, as the walk itself did)
            pieces.Add(new BandPiece.Threw(ExceptionDispatchInfo.Capture(x)));
        }
        return pieces;
    }

    /// <summary>A solid's box in model coordinates, around its 8 corners through the box's own transform (only ever
    /// bigger than the solid); null when Revit gives none or refuses, so a solid it can't box is cut, as before.</summary>
    private static Box3? BoxOf(Solid s)
    {
        try
        {
            if (s.GetBoundingBox() is not { } b)
                return null;
            return Box3.Turned(P(b.Min), P(b.Max), T(b.Transform));
        }
        catch (Exception)
        {
            return null;                                         // never thrown on: the walk goes on as it did
        }
    }

    /// <summary>How far apart (feet) a solid's box and the band's must be for the solid's cut to be skipped: far more
    /// than Revit's geometry tolerance, so a solid that comes near the band is always cut.</summary>
    private const double CutMargin = 1.0;

    /// <summary>The model elements (not view-specific) whose box meets <paramref name="box"/>, of the categories given
    /// (any for null), with their faces; with <paramref name="band"/>, also what of each lies in it. <paramref name="step"/>
    /// names the caller's steps in the log's read_steps (a room's under or over box, a stair run's, a railing's).</summary>
    private static List<NearbyElement>? Near(string step, Document doc, ElementId skip, Outline box, BuiltInCategory[]? categories, Solid? band = null)
    {
        try
        {
            var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false };
            var found = ReadSteps.Time(step + ".collect", () => Collect(doc, box));
            ReadSteps.Count(step + ".candidates", found.Count);
            ReadSteps.Max(step + ".candidates_per_call", found.Count);
            var list = new List<NearbyElement>();
            BandBoxes? bandBoxes = null;
            foreach (var e in found)
            {
                if (e.Id == skip)
                    continue;
                // what doesn't depend on the box looked round (whether it is a model element, its category, its
                // record with its faces): worked out once per read, as each look round worked it out before
                var key = GeometryKey.Of(e, options);
                var model = ModelKept.Get(key.Element, () => e.ViewSpecific || e.Category is not { CategoryType: Autodesk.Revit.DB.CategoryType.Model } c
                    ? null : c.BuiltInCategory);
                if (model is not { } cat)
                    continue;
                if (categories is not null && !categories.Contains(cat))
                    continue;
                var near = NearKept.Get(key, () =>
                {
                    var (faces, failed) = ReadSteps.Time(step + ".faces", () => Faces(e, options));
                    return new NearbyElement(e.UniqueId, cat.ToString(), e.Name, (e as FamilyInstance)?.Host?.UniqueId,
                                             faces, failed, BoxOf(e), Id(e.DemolishedPhaseId), Id(e.DesignOption?.Id))
                    {
                        // any element divided into parts (a structural foundation's slab too: the foot's landing PR)
                        HasParts = PartUtils.HasAssociatedParts(doc, e.Id),
                        GradeMarker = GradeMarkers.Is(e),
                    };
                });
                if (band is not null)
                {
                    // the band's box worked out at the first element that needs it, where each InBand worked it out
                    // before (a refusal there is the same refusal at the same element)
                    bandBoxes ??= BandBoxes.Of(band);
                    var (banded, bandFailed, openShells) = ReadSteps.Time(step + ".band", () => InBand(e, band, bandBoxes, options));
                    near = near with { Banded = banded, BandFailed = bandFailed, OpenShells = openShells };
                }
                list.Add(near);
            }
            ReadSteps.Count(step + ".read", list.Count);
            ReadSteps.Max(step + ".read_per_call", list.Count);
            return list;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Each element's <see cref="NearbyElement"/> as <see cref="Near"/> makes it before its band (the same for
    /// every box it is found in), kept by element and geometry options while <see cref="Read"/>'s scope is open, as
    /// <see cref="FacesKept"/>; and whether it is a model element, with its category (null when it isn't).</summary>
    private static readonly ReadMemo<GeometryKey, NearbyElement> NearKept = new();

    private static readonly ReadMemo<long, BuiltInCategory?> ModelKept = new();

    /// <summary>Whether each element has no body (<see cref="Bodiless"/>), by element id, worked out once for every
    /// opening it is near while <see cref="Read"/>'s scope is open (review: a wall or Toposolid near many openings).</summary>
    private static readonly ReadMemo<long, bool> BodilessKept = new();

    /// <summary>The model's element boxes (<see cref="BoxIndex"/>), listed once while <see cref="Read"/>'s scope is open.</summary>
    private static readonly ReadMemo<int, BoxIndex> IndexKept = new();

    /// <summary>How much an element's box is grown before it is left out of what Revit's box filter is run on: far more
    /// than any gap between the box Revit filters on and the one it gives (they are the same box).</summary>
    private const double IndexPad = 1.0;

    /// <summary>What <c>new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(new
    /// BoundingBoxIntersectsFilter(box))</c>, then <paramref name="then"/>, passes, in the order it gives them. With
    /// <see cref="Read"/>'s scope open, Revit's filters are run on <see cref="BoxIndex.Candidates"/> alone (every
    /// element whose box, grown a foot, meets the box, or with none: all that can pass), and what passes is put back
    /// in the model's order; with more candidates than a quarter of the model, or no scope open, on the whole model as
    /// before.</summary>
    private static List<Element> Collect(Document doc, Outline box, ElementFilter? then = null)
    {
        if (IndexKept.IsOpen)
        {
            var index = IndexKept.Get(0, () => ReadSteps.Time("inside.index", () => IndexOf(doc)));
            ReadSteps.Count("inside.index.asks");
            if (index.Candidates(new Box3(P(box.MinimumPoint), P(box.MaximumPoint)), IndexPad, index.Count / 4) is { } candidates)
            {
                ReadSteps.Count("inside.index.candidates", candidates.Count);
                if (candidates.Count == 0)
                    return [];
                var some = new FilteredElementCollector(doc, candidates.Select(k => new ElementId(k)).ToList()).WhereElementIsNotElementType()
                    .WherePasses(new BoundingBoxIntersectsFilter(box));
                return index.InOrder(then is null ? some : some.WherePasses(then), e => e.Id.Value).Where(e => !GradeMarkers.Is(e)).ToList();
            }
        }
        var all = new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(new BoundingBoxIntersectsFilter(box));
        // Gordium's own grade markers are never something drawn near a room, a stair or an opening (GOD-218's audit:
        // the architect places them a foot outside each wall, beside the windows): only the ground's points
        return (then is null ? all : all.WherePasses(then)).Where(e => !GradeMarkers.Is(e)).ToList();
    }

    /// <summary>Every element Revit's box filter can pass (those it passes for a box round the whole of any model), in
    /// the order it gives them, each with its box in model coordinates (null when it gives none, or refuses).</summary>
    private static BoxIndex IndexOf(Document doc)
    {
        const double Everywhere = 1e9;
        var all = new FilteredElementCollector(doc).WhereElementIsNotElementType()
            .WherePasses(new BoundingBoxIntersectsFilter(new Outline(new XYZ(-Everywhere, -Everywhere, -Everywhere), new XYZ(Everywhere, Everywhere, Everywhere))))
            .ToElements();
        ReadSteps.Count("inside.index.elements", all.Count);
        return new BoxIndex(all.Select(e => (e.Id.Value, ModelBox(e))).ToList());
    }

    private static Box3? ModelBox(Element e)
    {
        try
        {
            return e.get_BoundingBox(null) is { } b ? Box3.Turned(P(b.Min), P(b.Max), b.Transform is { } t ? T(t) : Reading.Transform3.Identity) : null;
        }
        catch (Exception)
        {
            return null;                                         // no box to tell by: always a candidate
        }
    }

    private static string Category(Element e) => e.Category is { } c ? c.BuiltInCategory.ToString() : "";

    private static RevitBox? BoxOf(Element e) =>
        e.get_BoundingBox(null) is { } b ? new RevitBox(P(b.Min), P(b.Max), b.Transform is { IsIdentity: false } bt ? T(bt) : null) : null;

    /// <summary>Every face of the element's solids (a family's instance geometry included), and whether anything in its
    /// geometry couldn't be read as faces (a mesh, <c>get_Geometry</c> throwing, an instance with no geometry, a kind
    /// not read, or a face Revit gives no edges or triangles for: then no faces at all).</summary>
    private static (List<SurfaceRecord>? Faces, bool Failed) Faces(Element e, Options options) =>
        FacesKept.Get(GeometryKey.Of(e, options), () => FacesRead(e, options));

    /// <summary>The inside read's <see cref="Faces"/>, kept by element and geometry options while
    /// <see cref="Read"/>'s scope is open: an element over 60 rooms read once, not 60 times. Kept only before the
    /// model changes, so what is kept is what would be read again; the list kept is handed to every record that
    /// asks, and nothing changes it (the records hold it as read-only).</summary>
    private static readonly ReadMemo<GeometryKey, (List<SurfaceRecord>? Faces, bool Failed)> FacesKept = new();

    /// <summary>An element and the geometry options it is read with: what its <c>get_Geometry</c> depends on, the
    /// document left unchanged.</summary>
    private readonly record struct GeometryKey(long Element, ViewDetailLevel Detail, bool NonVisible, bool References, long View)
    {
        internal static GeometryKey Of(Element e, Options o) =>
            new(e.Id.Value, o.DetailLevel, o.IncludeNonVisibleObjects, o.ComputeReferences, o.View?.Id.Value ?? -1);
    }

    /// <summary><see cref="Faces"/> worked out.</summary>
    private static (List<SurfaceRecord>? Faces, bool Failed) FacesRead(Element e, Options options)
    {
        var faces = new List<SurfaceRecord>();
        var failed = false;
        var unreadable = false;
        void Walk(GeometryElement g)
        {
            foreach (var o in g)
            {
                switch (o)
                {
                    case Solid s:
                        foreach (Face f in s.Faces)
                        {
                            // a face Revit gives no edges or triangles for (seen on real families: the Pacific
                            // Continental sample, 2026-11-20) can't be read: the element's geometry counts as failed,
                            // the cautious side, never a crash and never skipped
                            if (Surface(f) is { } face)
                                faces.Add(face);
                            else
                                unreadable = true;
                        }
                        break;
                    case GeometryInstance gi:
                        if (gi.GetInstanceGeometry() is { } inner)
                            Walk(inner);
                        else
                            failed = true;           // an instance with no geometry to read (round 5: as InBand)
                        break;
                    case GeometryElement nested:
                        Walk(nested);
                        break;
                    case Curve or PolyLine or Autodesk.Revit.DB.Point:
                        break;                       // lines and points: no body
                    default:
                        failed = true;               // a mesh over a room isn't read exactly, nor a kind not read
                        break;
                }
            }
        }
        try
        {
            if (e.get_Geometry(options) is { } g)
                Walk(g);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return (null, true);
        }
        // a face Revit couldn't give: none of the element's faces is passed on (its others alone could put a wall's
        // far face where its near one is, review round 1), only that its geometry failed
        return unreadable ? (null, true) : (faces, failed);
    }

    /// <summary>Points along an arc between its ends, as few as keep each chord within 1/16 in of the arc (its review: a
    /// point every 2 degrees made hundreds of route corners on a round table; at most 512, a third of a turn at most
    /// each), so the face's outline is read on the material's side of the arc, never inside it (round 3). An arc bulging
    /// out of the face (its centre on the face's side, by <c>Face.IsInside</c> just in from the arc's middle): the points
    /// of the polygon round it, each chord on a tangent, from the start's tangent to the end's. An arc bending into the
    /// face (a ring's inside, a C's front): points on the arc, its chords on the open side. Null for any other curve (an
    /// ellipse, a spline: their parameter isn't spaced by length), or where the side can't be told.</summary>
    private static List<Xyz>? Along(Curve c, Face f)
    {
        if (c is not Arc a || a.Radius <= 0)
            return null;
        var sweep = c.Length / a.Radius;
        var n = Steps(a);
        var mid = c.Evaluate(0.5, true);
        var inward = (a.Center - mid).Normalize() * Math.Min(a.Radius / 2, 1.0 / 192);
        // on the face's whole surface, its holes and edges aside (round 4: Face.Project gives null, or the nearest edge
        // point, for a point off the face, so a round hole was never read), then whether that point is on the face
        // (Surface.Project returns nothing and throws where the projection fails: Surface's catch then drops the face, the
        // cautious side; its skeptic)
        if (f.GetSurface() is not { } surface)
            return null;
        surface.Project(mid + inward, out var uv, out var off);
        if (off > 1e-6)
            return null;
        if (f.IsInside(uv))
        {
            // bulging out: the circumscribed polygon's corners at the half steps (each chord a tangent: the outline holds
            // the arc), its ends the arc's own (the start's tangent meets the first corner)
            var grow = 1 / Math.Cos(sweep / n / 2);
            return Enumerable.Range(1, n).Select(i => c.Evaluate((i - 0.5) / n, true)).Select(q => P(a.Center + (q - a.Center) * grow)).ToList();
        }
        return Enumerable.Range(1, n - 1).Select(i => P(c.Evaluate(i / (double)n, true))).ToList();
    }

    /// <summary>How many steps along an arc keep each chord within 1/16 in of it (at most a third of a turn each, 2 to
    /// 512 of them).</summary>
    private static int Steps(Arc a)
    {
        var step = Math.Min(2 * Math.Acos(Math.Max(-1, 1 - (1.0 / 192) / a.Radius)), 2 * Math.PI / 3);
        return (int)Math.Clamp(Math.Ceiling(a.Length / a.Radius / step), 2, 512);
    }

    /// <summary>A flat face's points: each curve's start and, along an arc, points on the arc itself (never
    /// <see cref="Along"/>'s polygon round an arc bulging out, whose corners stand up to 1/16 in outside it: a window's
    /// or door's drawn extent, read from these, would grow past its arched head, loosening the check that its clear
    /// opening fits inside it; the arc-points PR's review).</summary>
    private static IEnumerable<Xyz> OnFace(Curve c)
    {
        if (c is not Arc { Radius: > 0 } a)
            return new[] { P(c.GetEndPoint(0)) };
        var n = Steps(a);
        return Enumerable.Range(1, n - 1).Select(i => P(c.Evaluate(i / (double)n, true))).Prepend(P(c.GetEndPoint(0))).ToList();
    }

    /// <summary>A mesh's triangles, each its three corners.</summary>
    private static List<Xyz[]> TrianglesOf(Mesh m) =>
        Enumerable.Range(0, m.NumTriangles).Select(i => m.get_Triangle(i))
            .Select(t => new[] { P(t.get_Vertex(0)), P(t.get_Vertex(1)), P(t.get_Vertex(2)) }).ToList();

    /// <summary>A face as the reader's record, or null when Revit can't give its edges or its triangles.</summary>
    private static SurfaceRecord? Surface(Face f)
    {
        try
        {
            if (f.GetEdgesAsCurveLoops() is not { } edges)
                return null;
            var loops = edges
                .Select(l => (IReadOnlyList<LoopCurve>)l.Select(c => new LoopCurve(P(c.GetEndPoint(0)), c is Line, Along(c, f))).ToList()).ToList();
            ReadSteps.Count("inside.faces");
            if (f is PlanarFace pf)
            {
                var points = edges.SelectMany(l => l.SelectMany(OnFace)).ToList();
                // read exactly (every edge a line, or an arc with points along it): no triangles needed
                if (loops.All(l => l.All(c => c.IsLine || c.Along is { Count: > 0 })))
                    return new SurfaceRecord(true, P(pf.FaceNormal), loops, points);
                // read by its hull: its triangles tell the floor it stands over (the curved-face PR); none, and the face
                // is dropped (its element then refuses)
                ReadSteps.Count("inside.faces_triangulated");
                if (ReadSteps.Time("inside.triangulate", () => f.Triangulate()) is not { NumTriangles: > 0 } flat)
                    return null;
                return new SurfaceRecord(true, P(pf.FaceNormal), loops, points, TrianglesOf(flat));
            }
            ReadSteps.Count("inside.faces_triangulated");
            // no triangles (only vertices): dropped, its element then refusing, never a face whose floor goes unchecked
            // (review round 2 of the curved-face PR)
            if (ReadSteps.Time("inside.triangulate", () => f.Triangulate()) is not { NumTriangles: > 0, Vertices: { Count: > 0 } vertices } mesh)
                return null;
            return new SurfaceRecord(false, new Xyz(0, 0, 0), loops, vertices.Select(P).ToList(), TrianglesOf(mesh));
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return null;
        }
    }

    // ---- fire ratings as typed (the building facts' marks, PR D) -------------------------------------------------

    /// <summary>A text parameter as typed, or null when it is missing, not text, or blank.</summary>
    private static string? Typed(Parameter? p) =>
        p is { StorageType: StorageType.String } && p.AsString() is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    /// <summary>Every wall's Function, Structural Usage and level, for Table 601 (B4): never its rating, which is
    /// <see cref="WallRatingsOf"/>'s alone; null when the walls couldn't be listed.</summary>
    private static Dictionary<string, WallElement>? WallElementsOf(Document doc, List<string> diagnostics)
    {
        try
        {
            var out_ = new Dictionary<string, WallElement>(StringComparer.Ordinal);
            foreach (var w in new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>())
            {
                // only Exterior or Interior says the side: a foundation, retaining, soffit or core-shaft wall may be
                // either (a basement's perimeter wall is exterior), so it is sent as not read (review round 1 of B4)
                bool? exterior = w.WallType?.Function switch
                {
                    WallFunction.Exterior => true,
                    WallFunction.Interior => false,
                    _ => null,
                };
                bool? bearing;
                try { bearing = w.StructuralUsage != Autodesk.Revit.DB.Structure.StructuralWallUsage.NonBearing; }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { bearing = null; }
                out_[w.UniqueId] = new WallElement(exterior, bearing, doc.GetElement(w.LevelId)?.UniqueId,
                                                   Id(w.DemolishedPhaseId), Id(w.DesignOption?.Id), w.WallType?.Name);
            }
            return out_;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add("the walls' functions and structural usage couldn't be read: " + x.Message);
            return null;
        }
    }

    /// <summary>How many elements in Walls or Floors aren't a <c>Wall</c> or a <c>Floor</c> (an in-place wall or floor,
    /// a DirectShape from an import): their ratings aren't read, so no Table 601 rating is sent while any stands (review
    /// round 1 of B4); null when they couldn't be counted.</summary>
    private static int? OtherWallsAndFloorsOf(Document doc, List<string> diagnostics)
    {
        try
        {
            var n = 0;
            foreach (var category in new[] { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors })
                n += new FilteredElementCollector(doc).OfCategory(category).WhereElementIsNotElementType()
                    .Count(e => e is not Wall && e is not Floor);
            return n;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add("the walls and floors that aren't Revit walls or floors couldn't be counted: " + x.Message);
            return null;
        }
    }

    /// <summary>Every floor's type's Fire Rating as typed and its level, for Table 601 (B4); null when the floors
    /// couldn't be listed.</summary>
    private static List<FloorElement>? FloorElementsOf(Document doc, List<string> diagnostics)
    {
        try
        {
            return new FilteredElementCollector(doc).OfClass(typeof(Floor)).Cast<Floor>()
                .Select(f => new FloorElement(f.UniqueId, Typed(f.FloorType?.get_Parameter(BuiltInParameter.FIRE_RATING)),
                                              doc.GetElement(f.LevelId)?.UniqueId, Id(f.DemolishedPhaseId),
                                              Id(f.DesignOption?.Id), TopFacesOf(f), f.FloorType?.Name))
                .ToList();
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add("the floors' fire ratings couldn't be read: " + x.Message);
            return null;
        }
    }

    /// <summary>A floor's top faces' edge loops (<c>HostObjectUtils.GetTopFaces</c>: its outline and its openings,
    /// curves tessellated), in internal coordinates; null where any couldn't be read (then no story's floors pass on
    /// it).</summary>
    private static IReadOnlyList<IReadOnlyList<IReadOnlyList<Xyz>>>? TopFacesOf(Floor f)
    {
        try
        {
            var faces = new List<IReadOnlyList<IReadOnlyList<Xyz>>>();
            foreach (var r in HostObjectUtils.GetTopFaces(f))
            {
                if (f.GetGeometryObjectFromReference(r) is not Face face)
                    return null;
                faces.Add(face.GetEdgesAsCurveLoops().Select(loop => (IReadOnlyList<Xyz>)loop
                    .SelectMany(c => c is Line ? new[] { c.GetEndPoint(0) } : c.Tessellate().Take(Math.Max(1, c.Tessellate().Count - 1)))
                    .Select(P).ToList()).ToList());
            }
            return faces.Count > 0 ? faces : null;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Every roof (<c>RoofBase</c>: footprint and extrusion roofs) with its level, for Table 601 (the Stack B
    /// eval's P0); null when they couldn't be listed.</summary>
    private static List<OtherElement>? RoofElementsOf(Document doc, List<string> diagnostics)
    {
        try
        {
            return new FilteredElementCollector(doc).OfClass(typeof(RoofBase)).Cast<RoofBase>()
                .Select(r => new OtherElement(r.UniqueId, doc.GetElement(r.LevelId)?.UniqueId, Id(r.DemolishedPhaseId),
                                              Id(r.DesignOption?.Id)))
                .ToList();
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add("the roofs couldn't be listed: " + x.Message);
            return null;
        }
    }

    /// <summary>Every Generic Model and Mass at least <see cref="FireRatings.TallFeet"/> tall (its box), for Table 601
    /// (the Stack B eval's probe: one may be a bearing wall); null when they couldn't be listed.</summary>
    private static List<OtherElement>? TallGenericOrMassOf(Document doc, List<string> diagnostics)
    {
        try
        {
            var out_ = new List<OtherElement>();
            foreach (var category in new[] { BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_Mass })
                foreach (var e in new FilteredElementCollector(doc).OfCategory(category).WhereElementIsNotElementType())
                {
                    if (GradeMarkers.Is(e) || e.get_BoundingBox(null) is not { } box || box.Max.Z - box.Min.Z < FireRatings.TallFeet)
                        continue;
                    out_.Add(new OtherElement(e.UniqueId, doc.GetElement(e.LevelId)?.UniqueId, Id(e.DemolishedPhaseId),
                                              Id(e.DesignOption?.Id)));
                }
            return out_;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add("the Generic Models and Masses couldn't be listed: " + x.Message);
            return null;
        }
    }

    /// <summary>Every Shaft Opening's box (an <c>Opening</c> with no host); null when they couldn't be listed.</summary>
    private static List<RevitBox>? ShaftOpeningsOf(Document doc, List<string> diagnostics)
    {
        try
        {
            return new FilteredElementCollector(doc).OfClass(typeof(Opening)).Cast<Opening>()
                .Where(o => o.Host is null).Select(BoxOf).Select(b => b ?? new RevitBox(new Xyz(double.MinValue, double.MinValue, double.MinValue),
                                                                                       new Xyz(double.MaxValue, double.MaxValue, double.MaxValue)))
                .ToList();
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add("the shaft openings couldn't be listed: " + x.Message);
            return null;
        }
    }

    /// <summary>Whether the model has any design option; null when it couldn't be told.</summary>
    private static bool? DesignOptionsIn(Document doc, List<string> diagnostics)
    {
        try
        {
            return new FilteredElementCollector(doc).OfClass(typeof(DesignOption)).Any();
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add("the design options couldn't be listed: " + x.Message);
            return null;
        }
    }

    /// <summary>Whether anything other than a door or a window is set into or cut through the wall: an insert (a
    /// louver or grille family, an embedded curtain wall or storefront, an opening), a void instance cutting it, or a
    /// solid cut (Cut Geometry). Where it can't be told, true: never shown floor to floor on a guess (PR E).</summary>
    private static bool CutInto(Document doc, Wall w)
    {
        try
        {
            foreach (var id in w.FindInserts(true, true, true, true))
            {
                var cat = doc.GetElement(id)?.Category?.BuiltInCategory;
                if (cat is not (BuiltInCategory.OST_Doors or BuiltInCategory.OST_Windows))
                    return true;
            }
            // a wall split into parts may have some parts excluded, a hole the wall's own geometry doesn't show
            return InstanceVoidCutUtils.GetCuttingVoidInstances(w).Count > 0 || SolidSolidCutUtils.GetCuttingSolids(w).Count > 0
                   || PartUtils.HasAssociatedParts(doc, w.Id);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException
                                    or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return true;
        }
    }

    /// <summary>Every wall's type's Fire Rating and whether it is a curtain wall; null when the walls couldn't be listed.</summary>
    private static Dictionary<string, WallRating>? WallRatingsOf(Document doc, List<string> diagnostics)
    {
        try
        {
            var out_ = new Dictionary<string, WallRating>(StringComparer.Ordinal);
            // the walls an opening is cut through (a wall opening, a rectangular or arched cut): a gap in the wall
            // (PR E); doors and windows aren't Openings, read as openings of their own
            var cut = new FilteredElementCollector(doc).OfClass(typeof(Opening)).Cast<Opening>()
                .Where(o => o.Host is Wall).Select(o => o.Host.UniqueId).ToHashSet(StringComparer.Ordinal);
            foreach (var w in new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>())
            {
                var type = w.WallType;
                // a wall whose profile is edited may be full height in one place and low where it bounds a room: its
                // box's top isn't its top there, so none is given (the skeptics' check of PR D)
                var edited = w.SketchId != ElementId.InvalidElementId;
                // a top or base attached to a floor, roof or ceiling may step or slope along the wall, and a stacked
                // wall's parent stands for parts of other types: the box's top and base aren't the wall's where it
                // bounds a room, so none is given (the final skeptics' check of PR E)
                var attached = w.get_Parameter(BuiltInParameter.WALL_TOP_IS_ATTACHED)?.AsInteger() == 1
                               || w.get_Parameter(BuiltInParameter.WALL_BOTTOM_IS_ATTACHED)?.AsInteger() == 1;
                // layers extended past the wall's top or base, or sweeps in its type, make its box reach past its rated
                // core (the repeat skeptics' check of PR E): no top or base given
                var extended = Math.Abs(w.get_Parameter(BuiltInParameter.WALL_TOP_EXTENSION_DIST_PARAM)?.AsDouble() ?? 0) > 1e-9
                               || Math.Abs(w.get_Parameter(BuiltInParameter.WALL_BOTTOM_EXTENSION_DIST_PARAM)?.AsDouble() ?? 0) > 1e-9
                               || (type?.GetCompoundStructure()?.GetWallSweepsInfo(WallSweepType.Sweep).Count ?? 0) > 0;
                var box = edited || attached || extended || w.IsStackedWall ? null : w.get_BoundingBox(null);
                out_[w.UniqueId] = new WallRating(Typed(type?.get_Parameter(BuiltInParameter.FIRE_RATING)),
                                                  type?.Kind == WallKind.Curtain, box?.Max.Z, box?.Min.Z,
                                                  cut.Contains(w.UniqueId) || CutInto(doc, w));
            }
            return out_;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add("the walls' fire ratings couldn't be read: " + x.Message);
            return null;
        }
    }

    // ---- a window or door ---------------------------------------------------------------------------------------

    private static OpeningRecord OpeningOf(Document doc, FamilyInstance fi, Phase? phase, bool anyGround)
    {
        var type = doc.GetElement(fi.GetTypeId());
        var level = doc.GetElement(fi.LevelId) as Level;
        var (width, height) = TypeSize(type);
        var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false };
        var (faces, failed) = ReadSteps.Time("inside.opening.faces", () => Faces(fi, options));
        var cut = fi.Host is Wall wall ? ReadSteps.Time("inside.opening.cut", () => Cut(wall, fi, options)) : (null, null, ["its host isn't a wall"], false);
        return new OpeningRecord
        {
            UniqueId = fi.UniqueId,
            FromRoom = phase is null ? null : fi.get_FromRoom(phase)?.UniqueId,
            ToRoom = phase is null ? null : fi.get_ToRoom(phase)?.UniqueId,
            Host = fi.Host?.UniqueId,
            HostIsWall = fi.Host is Wall,
            LevelElevation = level?.ProjectElevation,
            LevelId = level?.UniqueId,
            WallSides = SidesOf(fi.Host),
            SillHeight = fi.get_Parameter(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM) is { HasValue: true } s ? s.AsDouble() : null,
            Location = fi.Location is LocationPoint lp ? P(lp.Point) : null,
            Along = P(fi.HandOrientation),
            TypeWidth = width,
            TypeHeight = height,
            TypeLengths = type is null ? new Dictionary<string, double>() : Lengths(type),
            TypeFireRating = Typed(type?.get_Parameter(BuiltInParameter.DOOR_FIRE_RATING)),
            Placed = failed || faces is null || faces.Count == 0 ? null : faces.SelectMany(f => f.Points).ToList(),
            WallOpening = cut.Points,
            WallOpeningBy = cut.By,
            WallOpeningUnread = cut.Unread,
            // what stands outside it, only where a ground is drawn (GroundReader reads the ground there)
            Around = anyGround ? ReadSteps.Time("inside.opening.around", () => AroundOf(doc, fi)) : null,
            Diagnostics = cut.Words,
        };
    }

    // ---- the ground (GroundReader) -------------------------------------------------------------------------------

    /// <summary>Every <c>Toposolid</c> and every older <c>TopographySurface</c>, each as triangles; null when they
    /// couldn't be listed (then no ground is read).</summary>
    internal static List<GroundRecord>? GroundsOf(Document doc, List<string> diagnostics)
    {
        try
        {
            var grounds = new List<GroundRecord>();
            foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(Toposolid)).WhereElementIsNotElementType().Cast<Toposolid>())
                grounds.Add(GroundOf(doc, s, "Toposolid", s.HostTopoId));
#pragma warning disable CS0618 // TopographySurface: older models still hold them, so they are read as ground too
            foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(TopographySurface)).WhereElementIsNotElementType().Cast<TopographySurface>())
                grounds.Add(GroundOf(doc, s, "TopographySurface", s.IsSiteSubRegion ? s.AsSiteSubRegion()?.HostId : null));
#pragma warning restore CS0618
            diagnostics.Add("grounds: " + string.Join("; ", grounds.Select(g =>
                $"{g.Kind} {g.UniqueId}: {(g.Triangles is { } x ? x.Count.ToString(CultureInfo.InvariantCulture) : "unread")} triangles")));
            return grounds;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            diagnostics.Add($"the grounds couldn't be listed ({x.GetType().Name}: {x.Message})");
            return null;
        }
    }

    /// <summary>A ground's triangles: each solid face's (<c>Face.Triangulate()</c>), each mesh's; null when any face
    /// gives none, <c>get_Geometry</c> refuses, or a piece of another kind is found (never the triangles read alone).</summary>
    private static GroundRecord GroundOf(Document doc, Element e, string kind, ElementId? host)
    {
        var triangles = new List<GroundTriangle>();
        var failed = false;
        void Add(Mesh m)
        {
            for (var i = 0; i < m.NumTriangles; i++)
            {
                var tr = m.get_Triangle(i);
                triangles.Add(new GroundTriangle(P(tr.get_Vertex(0)), P(tr.get_Vertex(1)), P(tr.get_Vertex(2))));
            }
        }
        void Walk(GeometryElement g)
        {
            foreach (var o in g)
            {
                switch (o)
                {
                    case Solid s:
                        foreach (Face f in s.Faces)
                        {
                            if (f.Triangulate() is { NumTriangles: > 0 } m)
                                Add(m);
                            else
                                failed = true;
                        }
                        break;
                    case Mesh m:
                        Add(m);
                        break;
                    case GeometryInstance gi:
                        if (gi.GetInstanceGeometry() is { } inner)
                            Walk(inner);
                        else
                            failed = true;
                        break;
                    case GeometryElement nested:
                        Walk(nested);
                        break;
                    case Curve or PolyLine or Autodesk.Revit.DB.Point:
                        break;
                    default:
                        failed = true;
                        break;
                }
            }
        }
        try
        {
            if (e.get_Geometry(Fine) is { } g)
                Walk(g);
            else
                failed = true;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            failed = true;
        }
        var name = doc.GetElement(e.GetTypeId())?.Name ?? e.Name;
        return new GroundRecord(e.UniqueId, kind, name, failed || triangles.Count == 0 ? null : triangles,
                                Id(e.DemolishedPhaseId), Id(e.DesignOption?.Id),
                                host is null || host == ElementId.InvalidElementId ? null : doc.GetElement(host)?.UniqueId,
                                Id(e.CreatedPhaseId));
    }

    /// <summary>Every model element (not view-specific) whose box meets the instance's own box widened
    /// <see cref="GroundReader.Around"/> in plan and reaching <see cref="GroundReader.Below"/> under it, each with its
    /// box, category, phase and option; null when it couldn't be looked for (no box, Revit refused).</summary>
    private static List<NearbyElement>? AroundOf(Document doc, FamilyInstance fi)
    {
        try
        {
            if (fi.get_BoundingBox(null) is not { } b)
                return null;
            // the same box an opening's reach is (ReadReuse.OpeningReach: what it reads round it, review round 2)
            var reach = ReadReuse.OpeningReach(Box3.Turned(P(b.Min), P(b.Max), b.Transform is { } bt ? T(bt) : Reading.Transform3.Identity));
            var outline = new Outline(new XYZ(reach.Min.X, reach.Min.Y, reach.Min.Z), new XYZ(reach.Max.X, reach.Max.Y, reach.Max.Z));
            var list = new List<NearbyElement>();
            var host = fi.Host?.Id;
            foreach (var e in Collect(doc, outline))
            {
                // a linked model and a 3D CAD import are kept whatever their category says (whether Revit Links is a
                // model category is to check, Records.cs; review round 4), as the outside reader keeps them
                var kept = e is RevitLinkInstance || (e is ImportInstance && !e.ViewSpecific);
                if (!kept && (e.ViewSpecific || e.Category is not { CategoryType: Autodesk.Revit.DB.CategoryType.Model }))
                    continue;
                var category = e.Category is { } c ? c.BuiltInCategory.ToString() : e is RevitLinkInstance ? "OST_RvtLinks" : "OST_ImportObjectStyles";
                list.Add(new NearbyElement(e.UniqueId, category, e.Name, (e as FamilyInstance)?.Host?.UniqueId,
                                           Box: BoxOf(e), PhaseDemolished: Id(e.DemolishedPhaseId), DesignOption: Id(e.DesignOption?.Id))
                         {
                             GradeMarker = GradeMarkers.Is(e),
                             // the opening and its own wall are never looked at for it (GroundReader): no geometry read
                             Bodiless = !kept && e.Id != fi.Id && e.Id != host && BodilessKept.Get(e.Id.Value, () => Bodiless(e)),
                         });
            }
            return list;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="e"/> has no body at all (<see cref="NearbyElement.Bodiless"/>, GOD-262): a model
    /// line (any <c>CurveElement</c>), or anything whose geometry at Fine, Medium and Coarse alike is curves and points
    /// alone, never a solid with volume or faces or a mesh, a family's geometry included. Its geometry not given, empty
    /// (a family's solids shown only at another detail level: geometry not got, never shown to be none) or not read is
    /// a body: never taken for none (review: empty geometry read as bodiless could hide a real object).</summary>
    private static bool Bodiless(Element e)
    {
        if (e is CurveElement)
            return true;
        static bool Body(GeometryElement g) => g.Any(o => o switch
        {
            Solid s => s.Volume > 0 || s.Faces.Size > 0,
            Mesh => true,
            GeometryInstance gi => gi.GetSymbolGeometry() is not { } inner || !inner.Any() || Body(inner),
            Curve or Autodesk.Revit.DB.Point or PolyLine => false,
            _ => true,
        });
        static bool OnlyCurves(GeometryElement? g) => g is not null && g.Any() && !Body(g);
        try
        {
            // a family's solids may be shown at one detail level alone: a body at any of the three is a body (review)
            return new[] { ViewDetailLevel.Fine, ViewDetailLevel.Medium, ViewDetailLevel.Coarse }
                .All(level => OnlyCurves(e.get_Geometry(new Options { DetailLevel = level, IncludeNonVisibleObjects = false })));
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>A window or door type's own Width and Height, or null where it has none.</summary>
    internal static (double? Width, double? Height) TypeSize(Element? type)
    {
        double? Get(params BuiltInParameter[] ps)
        {
            foreach (var p in ps)
                if (type?.get_Parameter(p) is { HasValue: true, StorageType: StorageType.Double } v)
                    return v.AsDouble();
            return null;
        }
        return (Get(BuiltInParameter.WINDOW_WIDTH, BuiltInParameter.DOOR_WIDTH, BuiltInParameter.FAMILY_WIDTH_PARAM),
                Get(BuiltInParameter.WINDOW_HEIGHT, BuiltInParameter.DOOR_HEIGHT, BuiltInParameter.FAMILY_HEIGHT_PARAM));
    }

    /// <summary>Every length parameter on the type, by name (the first of a name only).</summary>
    private static Dictionary<string, double> Lengths(Element type)
    {
        var lengths = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (Parameter p in type.Parameters)
            if (p.HasValue && p.StorageType == StorageType.Double && p.Definition is { } d && d.GetDataType() == SpecTypeId.Length)
                lengths.TryAdd(d.Name, p.AsDouble());
        return lengths;
    }

    /// <summary>The points of the faces of the host wall that this window or door cut (the faces whose
    /// <c>Element.GetGeneratingElementIds</c> name it: shown to work on houses 1, 2 and 5 in Revit 2027.4, trial run 6),
    /// how they were found, and what was looked at (the boxes and the ids generating the wall's faces, for a future
    /// failure's log). Never the window's own geometry or its Sill Height; nothing found is none.</summary>
    private static (List<Xyz>? Points, string? By, List<string> Words, bool Unread) Cut(Wall wall, FamilyInstance fi, Options options)
    {
        var words = new List<string>();
        var faces = new List<(Face Face, List<Xyz> Points, ICollection<ElementId> By)>();
        var unreadable = 0;
        void Walk(GeometryElement g)
        {
            foreach (var o in g)
            {
                if (o is Solid s)
                {
                    foreach (Face f in s.Faces)
                    {
                        // a face Revit gives no edges for, or that throws (as Surface: the Pacific Continental sample,
                        // 2026-11-20), can't be read: it may be the one this window cut, so the cut is unread below
                        try
                        {
                            if (f.GetEdgesAsCurveLoops() is { } loops)
                                faces.Add((f, loops.SelectMany(l => l.Select(c => P(c.GetEndPoint(0)))).ToList(),
                                           wall.GetGeneratingElementIds(f)));
                            else
                                unreadable++;
                        }
                        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException
                                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
                        {
                            unreadable++;
                        }
                    }
                }
                else if (o is GeometryInstance gi && gi.GetInstanceGeometry() is { } inner)
                    Walk(inner);
            }
        }
        try
        {
            if (wall.get_Geometry(options) is { } g)
                Walk(g);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            words.Add($"the wall's geometry couldn't be read ({x.GetType().Name}: {x.Message})");
            return (null, null, words, true);
        }
        if (unreadable > 0)
        {
            // never the faces that could be read alone: the bottom of the cut could be on the one that couldn't
            words.Add($"{unreadable} of the wall's faces couldn't be read (Revit gave no edges for them, or refused): " +
                      "the opening this window cuts is unread");
            return (null, null, words, true);
        }
        var fb = fi.get_BoundingBox(null);
        var wb = wall.get_BoundingBox(null);
        words.Add($"window box z {fb?.Min.Z:0.####}..{fb?.Max.Z:0.####}, wall box z {wb?.Min.Z:0.####}..{wb?.Max.Z:0.####} (internal ft), " +
                  $"family placement {fi.Symbol?.Family?.FamilyPlacementType}");
        words.Add($"host (FamilyInstance.Host) {fi.Host?.Id.Value}, wall {wall.Id.Value} {wall.UniqueId}: {faces.Count} faces; ids generating them: " + string.Join(", ",
            faces.SelectMany(f => f.By).Distinct().Select(id => wall.Document.GetElement(id) is { } e
                ? $"{e.Category?.BuiltInCategory.ToString() ?? "?"} {id.Value}{(id == fi.Id ? " (this window)" : "")}" : $"{id.Value}")));
        var named = faces.Where(f => f.By.Contains(fi.Id)).SelectMany(f => f.Points).ToList();
        if (named.Count > 0)
            return (named, "the wall's faces Revit says this window generated (GetGeneratingElementIds)", words, false);
        // nothing else stands in for it: HostObject.FindInserts listed no inserts at all even on walls the windows did
        // cut (trial run 6, Revit 2027.4), so it is no evidence either way and isn't used
        words.Add("no face of the wall names this window as generating it: the window cut nothing found");
        return (null, null, words, false);
    }

    internal static Xyz P(XYZ p) => new(p.X, p.Y, p.Z);

    private static Reading.Transform3 T(Transform t) => new(P(t.Origin), P(t.BasisX), P(t.BasisY), P(t.BasisZ));
}
