using System.Text.Json.Nodes;

namespace Gordium.Revit.Reading;

/// <summary>The description's <c>fire_ratings</c>, for Table 601's ratings of building elements (Chapters 5 and 6's B4,
/// docs/decisions/2026-12-15_ny_building_chapters_5_6.md): every wall with its type's Fire Rating as typed, whether it
/// is a curtain wall, exterior and bearing, and its level; every floor with its type's Fire Rating and its level. A
/// wall's rating is <see cref="InteriorRecords.WallRatings"/>'s, the one read the doors' host walls use, never read
/// again here, so a wall never has two ratings; the checker reads the text as a duration
/// (model_measurement/fire_rating.py), as it reads every other rating. Ordered by <c>UniqueId</c>, so the same model
/// sends the same description.</summary>
public static class FireRatings
{
    /// <summary>A Generic Model or Mass this tall (ft) or taller may stand for a story's bearing wall (the Stack B
    /// eval's probe).</summary>
    public const double TallFeet = 6.0;

    /// <summary>Why no <c>fire_ratings</c> can stand for every wall and floor of the building (review round 1 of B4): a
    /// closed workset or a linked model may hold walls or floors (a structural link's bearing walls), and an in-place
    /// or imported wall or floor isn't a Revit wall or floor; empty where nothing stops them.</summary>
    public static List<string> NotRead(RevitModel model)
    {
        var why = new List<string>();
        if (model.Interior is not { } records)
            return ["the model's inside wasn't read"];
        foreach (var w in model.UserWorksets.Where(w => !w.IsOpen))
            why.Add($"Workset \"{w.Name}\" is closed: a wall or floor could be in it (open it)");
        foreach (var link in records.Links ?? [])
            why.Add($"Linked model \"{link.Name}\": walls and floors in a linked model aren't read");
        if (records.OtherWallsAndFloors is not { } other)
            why.Add("the walls and floors that aren't Revit walls or floors couldn't be counted");
        else if (other > 0)
            why.Add($"{other} in-place or imported wall(s) or floor(s): their ratings aren't read");
        return why;
    }

    /// <summary>The <c>fire_ratings</c> object, or null where the walls' ratings, their functions or the floors weren't
    /// read, or <see cref="NotRead"/> gives a reason (then none is sent, and every Table 601 row needs review).</summary>
    public static JsonObject? Of(RevitModel model)
    {
        if (NotRead(model).Count > 0)
            return null;
        return OfRecords(model.Interior, model);
    }

    /// <summary>The <c>fire_ratings</c> object from the records alone (no check of what may be missing: <see
    /// cref="Of(RevitModel)"/> is the description's), or null where any of the three lists wasn't read. With the model,
    /// a wall or floor demolished, or in a design option not checked, is left out (review round 3 of B4: as stairs and
    /// ramps, <c>SiteReader.InDesignChecked</c>), never a fail it isn't in the design for, nor a story's floor.</summary>
    public static JsonObject? OfRecords(InteriorRecords? records, RevitModel? model = null)
    {
        if (records is not { WallRatings: { } ratings, WallElements: { } elements, FloorElements: { } floors })
            return null;
        bool InDesign(string? demolished, string? option) =>
            model is null || SiteReader.InDesignChecked(model, demolished, option);
        // where each wall stands (review round 2 of B4): on the building's outer outline of a level (Revit's rooms', the
        // stories' own outline, GrossAreas) or not; null where its level's outline wasn't read, so a Function label is
        // trusted only where the outline agrees with it
        var outlined = (records.GrossAreas ?? new Dictionary<string, GrossArea>())
            .Where(g => g.Value.Loops is not null)
            .ToDictionary(g => g.Key, g => g.Value.Loops!.SelectMany(l => l).Select(b => b.Element)
                .OfType<string>().ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        bool? OnOutline(string id, string? level) =>
            outlined.Values.Any(o => o.Contains(id)) ? true
            : level is not null && outlined.ContainsKey(level) ? false : null;
        var walls = new JsonArray();
        foreach (var id in ratings.Keys.Union(elements.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            ratings.TryGetValue(id, out var r);
            elements.TryGetValue(id, out var e);
            if (e is not null && !InDesign(e.PhaseDemolished, e.DesignOption))
                continue;
            walls.Add(new JsonObject
            {
                ["id"] = id,
                ["fire_rating"] = r?.FireRating,
                ["curtain"] = r?.Curtain,
                ["exterior"] = e?.Exterior,
                ["bearing"] = e?.Bearing,
                ["on_outline"] = OnOutline(id, e?.LevelId),
                ["level"] = e?.LevelId,
                ["type"] = e?.TypeName,
            });
        }
        Xyz Shared(Xyz p) => model is null ? p : model.InternalToShared.Apply(p);
        JsonNode? Faces(IReadOnlyList<IReadOnlyList<IReadOnlyList<Xyz>>>? faces) =>
            faces is null ? null : new JsonArray(faces.Select(face => (JsonNode)new JsonArray(face.Select(loop =>
                (JsonNode)new JsonArray(loop.Select(Shared).Select(q => (JsonNode)new JsonArray(q.X, q.Y)).ToArray())).ToArray())).ToArray());
        var floorList = new JsonArray();
        foreach (var f in floors.Where(f => InDesign(f.PhaseDemolished, f.DesignOption)).OrderBy(f => f.UniqueId, StringComparer.Ordinal))
            floorList.Add(new JsonObject
            {
                ["id"] = f.UniqueId, ["fire_rating"] = f.FireRating, ["level"] = f.LevelId,
                ["faces"] = Faces(f.Faces), ["type"] = f.TypeName,
            });
        var out_ = new JsonObject { ["walls"] = walls, ["floors"] = floorList };
        // the roofs' levels and the tall Generic Models and Masses (the Stack B eval): left out where they weren't
        // read, so the checker passes no story's floors, or no row on every wall, on what it can't see
        if (records.RoofElements is { } roofs)
        {
            var roofList = new JsonArray();
            foreach (var r in roofs.Where(r => InDesign(r.PhaseDemolished, r.DesignOption)).OrderBy(r => r.UniqueId, StringComparer.Ordinal))
                roofList.Add(new JsonObject
                {
                    ["id"] = r.UniqueId, ["level"] = r.LevelId, ["fire_rating"] = r.FireRating, ["type"] = r.TypeName,
                    ["faces"] = Faces(r.Faces),
                });
            out_["roofs"] = roofList;
        }
        // the roofs that aren't Revit roofs (in-place, imported), whose ratings aren't read (GOD-100): left out where
        // they weren't counted, so no roof construction passes on what can't be seen
        if (records.OtherRoofs is { } otherRoofs)
            out_["roofs_other"] = otherRoofs;
        // their ids, so the row's card lists them (review round 1 of the Stack B eval fixes; was a count)
        if (records.TallGenericOrMass is { } tall)
            out_["generic_or_mass"] = new JsonArray(tall.Where(t => InDesign(t.PhaseDemolished, t.DesignOption))
                .Select(t => t.UniqueId).Order(StringComparer.Ordinal).Select(id => (JsonNode)id).ToArray());
        return out_;
    }
}
