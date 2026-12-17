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
    /// <summary>The <c>fire_ratings</c> object, or null where the walls' ratings, their functions or the floors weren't
    /// read (then none is sent, and every Table 601 row needs review).</summary>
    public static JsonObject? Of(InteriorRecords? records)
    {
        if (records is not { WallRatings: { } ratings, WallElements: { } elements, FloorElements: { } floors })
            return null;
        var walls = new JsonArray();
        foreach (var id in ratings.Keys.Union(elements.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            ratings.TryGetValue(id, out var r);
            elements.TryGetValue(id, out var e);
            walls.Add(new JsonObject
            {
                ["id"] = id,
                ["fire_rating"] = r?.FireRating,
                ["curtain"] = r?.Curtain,
                ["exterior"] = e?.Exterior,
                ["bearing"] = e?.Bearing,
                ["level"] = e?.LevelId,
            });
        }
        var floorList = new JsonArray();
        foreach (var f in floors.OrderBy(f => f.UniqueId, StringComparer.Ordinal))
            floorList.Add(new JsonObject { ["id"] = f.UniqueId, ["fire_rating"] = f.FireRating, ["level"] = f.LevelId });
        return new JsonObject { ["walls"] = walls, ["floors"] = floorList };
    }
}
