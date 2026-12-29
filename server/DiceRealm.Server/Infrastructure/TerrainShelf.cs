using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Infrastructure;

// Where the ground read off each battle picture is kept: by the picture and the number of its squares.
public static class TerrainShelf
{
    private static string PathOf(string root, string hash, BoardCombatLayout layout) => Path.Combine(root, "map-terrain", $"{hash}-{layout.Width}x{layout.Height}.json");
    public static void Save(string root, string hash, BoardCombatLayout layout, MapTerrain terrain) => JsonFiles.Write(PathOf(root, hash, layout), terrain);
    public static MapTerrain? Read(string root, string hash, BoardCombatLayout layout)
    {
        string path = PathOf(root, hash, layout);
        return JsonFiles.IsHash(hash) && File.Exists(path) && JsonFiles.Read<MapTerrain>(path) is { } terrain && terrain.Fits(layout) ? terrain : null;
    }

    // The picture may still be being read when a fight breaks out on it. Until then it is open ground; from then on it has its
    // walls, once nobody is halfway along a way worked out without them.
    public static void Settle(string root, Campaign c)
    {
        if (c.StandardCombatFlow?.Steps.Count > 0 || c.Combat is not { Status: "active", Cells.Length: 0, BoardLayout: { } layout } fight || Read(root, layout.ContentHash, layout) is not { } terrain) return;
        fight.Cells = MapTerrain.Around(terrain.Cells(), layout.Width, layout.Height, fight.Units);
    }
}
