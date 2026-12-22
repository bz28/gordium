using System.Text.Json.Nodes;
using Autodesk.Revit.DB;

namespace GordiumDocs;

/// <summary>Step 04's changes to the model itself, each asked for by one pick in the pane and written as one undo: one
/// wall's type, one door's type, or a wall placed along a room separation line. Then the model is read and checked again.</summary>
internal sealed partial class DocJob
{
    public void Retype(string element, string type)
    {
        Pane.Busy();
        Working = true;
        On(ui =>
        {
            var doc = ui.Document;
            if (doc.IsReadOnly)
                throw new InvalidOperationException("this project is read-only: save a copy to change types in");
            var e = doc.GetElement(element) ?? throw new InvalidOperationException("that wall or door isn't in the model any more: check again");
            var to = doc.GetElement(type) as ElementType ?? throw new InvalidOperationException("that type isn't in the model any more: check again");
            if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, e.Id, out var owner) == CheckoutStatus.OwnedByOtherUser)
                throw new InvalidOperationException($"checked out by {owner}: nothing was changed");
            var said = "";
            switch (e, to)
            {
                case (Wall wall, WallType walls):
                    // a basic wall made a curtain or stacked wall (or the other way) loses its doors and joins: not from here
                    if (wall.WallType.Kind != walls.Kind)
                        throw new InvalidOperationException($"{walls.Name} is another kind of wall (curtain, stacked or basic) than this one: change it in Revit. Nothing was changed");
                    InOneUndo(doc, "Gordium: Change wall type", () => wall.WallType = walls);
                    said = $"Wall changed in the model to {walls.Name}. Ctrl+Z in Revit undoes it.";
                    break;
                case (FamilyInstance { Category.BuiltInCategory: BuiltInCategory.OST_Doors } door, FamilySymbol { Category.BuiltInCategory: BuiltInCategory.OST_Doors } doors):
                    InOneUndo(doc, "Gordium: Change door type", () =>
                    {
                        if (!doors.IsActive)
                            doors.Activate();
                        door.Symbol = doors;
                    });
                    said = $"Door changed in the model to {doors.FamilyName}: {doors.Name}. Ctrl+Z in Revit undoes it.";
                    break;
                case (ModelCurve { Category.BuiltInCategory: BuiltInCategory.OST_RoomSeparationLines } line, WallType walls):
                    if (walls.Kind != WallKind.Basic)
                        throw new InvalidOperationException($"{walls.Name} is a curtain or stacked wall: place it in Revit. Nothing was changed");
                    InOneUndo(doc, "Gordium: Place wall", () => Along(doc, line, walls),
                        BuiltInFailures.OverlapFailures.WallRoomSeparationOverlap);       // the line it replaces, deleted in the same step
                    said = $"Wall placed in the model as {walls.Name}, where the room separation line was. Ctrl+Z in Revit undoes it.";
                    break;
                default:
                    throw new InvalidOperationException("that type can't be given to that element: nothing was changed");
            }
            Ask(doc, new JsonObject { ["read"] = Read(doc) }, answer =>
            {
                Pane.Answer(answer);
                Pane.FireNote(said);
            });
        });
    }

    /// <summary>A wall of the type along a room separation line, from the line's level up to the next level (10 ft where
    /// there is none), in the line's phase; the line it takes the place of goes, in the same undo.</summary>
    private static void Along(Document doc, ModelCurve line, WallType type)
    {
        var level = doc.GetElement(line.LevelId) as Level
            ?? new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Where(l => Math.Abs(l.ProjectElevation - line.GeometryCurve.GetEndPoint(0).Z) < 0.01).FirstOrDefault()
            ?? throw new InvalidOperationException("the room separation line's level wasn't found: nothing was changed");
        var above = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Where(l => l.ProjectElevation > level.ProjectElevation + 1)
            .OrderBy(l => l.ProjectElevation).FirstOrDefault();
        var curve = line.GeometryCurve;
        var created = line.CreatedPhaseId;
        var wall = Wall.Create(doc, curve, type.Id, level.Id, above is null ? 10 : above.ProjectElevation - level.ProjectElevation, 0, false, false);
        if (above is not null)
            wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE)?.Set(above.Id);
        if (created != ElementId.InvalidElementId && wall.get_Parameter(BuiltInParameter.PHASE_CREATED) is { IsReadOnly: false } phase)
            phase.Set(created);
        doc.Delete(line.Id);
    }
}
