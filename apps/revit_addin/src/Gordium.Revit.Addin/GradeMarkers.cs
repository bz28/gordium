using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>
/// Gordium's spot-grade markers (docs/revit/revit_reading_design.md section 5; GOD-218): the one maker every marker comes
/// from, the architect's (the Setup form's Place spot grades, SetupRun.PlaceSpots), the test builds' (ModelBuild) and
/// the conformance scenes' (SceneDraw), so all three are the same element the reader reads (RevitRead.Mark): a
/// DirectShape in Generic Models whose <c>ApplicationId</c> is Gordium's and <c>ApplicationDataId</c> its set (spot or
/// finished, never changed after: Revit's UI can't edit either, so a marker changes set only by being placed again),
/// holding exactly one Point (RevitRead.MarkerPoint reads it) and the lines it is drawn with (SpotGrades.Shape: a
/// point alone may not show in a view), and named for its set.
/// </summary>
internal static class GradeMarkers
{
    /// <summary>A marker of <paramref name="kind"/> at <paramref name="at"/> (Revit's internal coordinates), inside the
    /// caller's open transaction.</summary>
    internal static DirectShape Place(Document doc, XYZ at, SpotKind kind)
    {
        var ds = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
        ds.ApplicationId = RevitRead.MarkApplication;
        ds.ApplicationDataId = kind == SpotKind.Plain ? RevitRead.SpotMark : RevitRead.FinishedMark;
        var shape = new List<GeometryObject> { Autodesk.Revit.DB.Point.Create(at) };
        foreach (var (a, b) in SpotGrades.Shape(kind))
            shape.Add(Autodesk.Revit.DB.Line.CreateBound(new XYZ(at.X + a.X, at.Y + a.Y, at.Z), new XYZ(at.X + b.X, at.Y + b.Y, at.Z)));
        ds.SetShape(shape);
        ds.SetName(SpotGrades.MarkerName(kind));
        return ds;
    }

    /// <summary>Whether <paramref name="e"/> is one of Gordium's grade markers (either set): the readers of what stands
    /// near a room, a stair or an opening never take one for an obstacle, a stair or anything drawn (GOD-218's audit).</summary>
    internal static bool Is(Element e) =>
        e is DirectShape { ApplicationId: RevitRead.MarkApplication, ApplicationDataId: RevitRead.SpotMark or RevitRead.FinishedMark };

    /// <summary>Whether the project has anything a marker may be placed on (SpotGrades.Ground).</summary>
    internal static bool AnyGround(Document doc) =>
        SpotGrades.Ground.Any(name => Enum.TryParse<BuiltInCategory>(name, out var c)
                                      && new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType().Any(e => !e.ViewSpecific));

    /// <summary>Revit's pick of the ground until Esc, each click a marker of <paramref name="kind"/> at the plan point
    /// clicked, at the top of the clicked ground there (its own triangles: SpotGrades.TopAt), drawn at once in its own transaction inside one group,
    /// assimilated at the end: one undo step for the session. How many were placed (0: the group rolled back, nothing
    /// changed). The pane's picking card says what Revit waits for.</summary>
    internal static int PlaceByPicks(UIDocument ui, SpotKind kind, Dictionary<string, object?> log)
    {
        var doc = ui.Document;
        var placed = new List<string>();
        var checkedModel = PhasesAndOptions(doc);
        var filter = new GroundOnly(checkedModel);
        List<GroundRecord>? grounds = null;     // read at the first click, once a session
        var refused = new List<string>();
        using var group = new TransactionGroup(doc, SpotGrades.UndoName(kind, 1));
        group.Start();
        ResultsPane.Picking(true, SpotGrades.PickCard(kind));
        try
        {
            while (true)
            {
                Reference picked;
                try
                {
                    picked = ui.Selection.PickObject(ObjectType.PointOnElement, filter, SpotGrades.Prompt(kind));
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    break;
                }
                if (picked?.GlobalPoint is not { } at)
                {
                    refused.Add("no point from Revit");
                    ResultsPane.Say(SpotGrades.NoPoint);
                    continue;
                }
                var on = doc.GetElement(picked);
                // never ground a regrading demolished, nor ground in an option the check doesn't read (review round 4: a
                // view showing demolished elements lets a click land on the existing Toposolid)
                if (on is not null
                    && !SpotGrades.Clickable(checkedModel, RevitRead.Id(on.DemolishedPhaseId), RevitRead.Id(on.DesignOption?.Id)))
                {
                    ResultsPane.Say(SpotGrades.NotChecked);
                    continue;
                }
                // never on one of two grounds of the design lying there at different heights (review round 5: a survey
                // kept under a regrade is higher where the site is cut); the openings' reader refuses the same layout
                if (SpotGrades.TwoGrounds(checkedModel, grounds ??= RevitInterior.GroundsOf(doc, []), at.X, at.Y) is { } two)
                {
                    ResultsPane.Say(two);
                    continue;
                }
                // the ground's elevation from its own triangles, the ones the check reads (live check, 2026-12-25: the
                // clicked face wasn't found from the reference, so every click was refused; a plan click's Z may be the
                // view's cut height, never the ground): the top of the clicked ground over the plan point clicked, so a
                // side, cut face or underside click is placed at the top above it, never low
                var record = grounds?.FirstOrDefault(g => g.UniqueId == on?.UniqueId);
                if (SpotGrades.TopAt(record, at.X, at.Y) is not { } top)
                {
                    refused.Add(FormattableString.Invariant($"({at.X:0.###}, {at.Y:0.###}, {at.Z:0.###}) on {on?.UniqueId}: {(record is null ? "ground not read" : record.Triangles is null ? "ground's triangles not read" : "no triangle there")}"));
                    ResultsPane.Say(SpotGrades.NoTop);
                    continue;
                }
                var spot = new XYZ(at.X, at.Y, top);
                using var t = new Transaction(doc, SpotGrades.UndoName(kind, 1));
                t.Start();
                var ds = Place(doc, spot, kind);
                if (t.Commit() == TransactionStatus.Committed)
                    placed.Add(FormattableString.Invariant($"{ds.UniqueId} at ({spot.X:0.###}, {spot.Y:0.###}, {spot.Z:0.###}) on {on?.Category?.BuiltInCategory} {on?.UniqueId}, clicked at z {at.Z:0.###}"));
            }
        }
        finally
        {
            ResultsPane.Picking(false);
            if (placed.Count == 0)
                group.RollBack();
            else
            {
                group.SetName(SpotGrades.UndoName(kind, placed.Count));
                group.Assimilate();
            }
        }
        log["spots_placed"] = placed;
        log["clicks_refused"] = refused;
        return placed.Count;
    }

    /// <summary>Lets a pick land only on the ground the check reads (SpotGrades.Ground's categories, never demolished
    /// nor in an option left out: SpotGrades.Clickable), so Revit's click passes over the rest to what is under it
    /// (review round 5); PlaceByPicks checks again after the pick.</summary>
    private sealed class GroundOnly(RevitModel checkedModel) : ISelectionFilter
    {
        public bool AllowElement(Element elem) =>
            elem.Category is { } c && SpotGrades.Ground.Contains(c.BuiltInCategory.ToString())
            && SpotGrades.Clickable(checkedModel, RevitRead.Id(elem.DemolishedPhaseId), RevitRead.Id(elem.DesignOption?.Id));

        public bool AllowReference(Reference reference, XYZ position) => true;
    }


    /// <summary>How many markers of each set the project holds that the check reads (its own elements: a linked model's
    /// are read with the link): never one demolished, nor one in a design option the check doesn't look at
    /// (SpotGrades.Count, by the reader's own rule).</summary>
    internal static SpotCounts Count(Document doc)
    {
        var markers = new List<(SpotKind, string?, string?)>();
        foreach (var ds in new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>())
        {
            if (ds.ApplicationId != RevitRead.MarkApplication)
                continue;
            SpotKind? kind = ds.ApplicationDataId == RevitRead.SpotMark ? SpotKind.Plain
                : ds.ApplicationDataId == RevitRead.FinishedMark ? SpotKind.Finished : null;
            if (kind is { } k)
                markers.Add((k, RevitRead.Id(ds.DemolishedPhaseId), RevitRead.Id(ds.DesignOption?.Id)));
        }
        return SpotGrades.Count(PhasesAndOptions(doc), markers);
    }

    /// <summary>The document's phases and design options, all the reader's rule (SiteReader.InDesignChecked) needs.</summary>
    private static RevitModel PhasesAndOptions(Document doc) => new()
    {
        Document = doc.Title,
        Phases = doc.Phases.Cast<Phase>().Select(p => RevitRead.Id(p.Id)!).ToList(),
        OptionSets = RevitRead.OptionSets(doc),
        ActiveOption = RevitRead.Id(DesignOption.GetActiveDesignOptionId(doc)),
    };
}
