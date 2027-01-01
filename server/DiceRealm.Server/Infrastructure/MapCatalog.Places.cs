using System.Text.Json;
using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Infrastructure;

// Pictures of an adventure's places, kept for every room that plays it. A place is known by what the adventure says of it
// (its title, description and recorded features) and the scale it is drawn at, not by the words the picture was asked for
// in, the adventure's version or the provider: none of those makes it another place.
public sealed partial class MapCatalog
{
    // Raise this only when every place is meant to be drawn anew.
    private const string PlaceDrawing = "top-down-v1";
    private sealed record PlacePicture(string ContentHash, DateTimeOffset AskedAt, MapPublicExit[] Exits);

    private string? PlacePath(SavedMap map)
    {
        if (map.AutomaticSceneId is null || map.Specification.GenerationBasis is not { } place || map.Specification.ReferenceImages.Length > 0 ||
            map.AutomaticPurpose == "tactical" && map.AutomaticTacticalExtentFeet is null) return null;
        string key = JsonFiles.Hash(JsonSerializer.Serialize(new
        {
            PlaceDrawing, place.Adventure.Id, place.SceneId, place.Title, place.Summary, Features = place.Places.Select(p => new { p.Name, p.Summary }),
            map.AutomaticPurpose, map.Specification.Kind, map.AutomaticTacticalExtentFeet, map.Specification.Width, map.Specification.Height
        }, JsonFiles.Options));
        return Path.Combine(images, key + ".place.json");
    }
    private static PlacePicture[] Pictures(string path) => File.Exists(path) ? JsonFiles.Read<PlacePicture[]>(path) : [];
    private void KeepForPlace(SavedMap map)
    {
        if (map.Status != "ready" || PlacePath(map) is not { } path) return;
        var kept = Pictures(path);
        if (kept.All(p => p.ContentHash != map.ContentHash) && ValidImage(map.ContentHash))
            JsonFiles.Write(path, (PlacePicture[])[.. kept, new(map.ContentHash, map.CreatedAt, map.Specification.GenerationBasis!.Exits)]);
    }
    // The picture this room may use: one that shows no way out the room has not learned of, nor one on another side than the
    // adventure has it, the fullest first, then the newest.
    // Its ways out come with it, for that is where they are drawn.
    private SavedMap? Reused(SavedMap map)
    {
        if (CachedHash(map) is { } same) return Ready(map, same);
        if (PlacePath(map) is not { } path) return null;
        var known = map.Specification.GenerationBasis!.Exits.ToDictionary(e => e.SceneId, e => e.Side, StringComparer.Ordinal);
        return Pictures(path).Where(p => p.Exits.All(e => known.TryGetValue(e.SceneId, out string? side) && (side is null || side == e.Side)) && ValidImage(p.ContentHash))
            .OrderByDescending(p => p.Exits.Length).ThenByDescending(p => p.AskedAt).FirstOrDefault() is { } picture
            ? Ready(map with { Specification = map.Specification with { GenerationBasis = map.Specification.GenerationBasis with { Exits = picture.Exits } } }, picture.ContentHash)
            : null;
    }
}
