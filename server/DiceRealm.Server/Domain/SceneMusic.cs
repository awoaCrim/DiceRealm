using System.Text.Json.Serialization;

namespace DiceRealm.Server.Domain;

// How the last telling left the room to feel, in the host's own word, for this place only.
public sealed record SceneMood(string Value, string SceneId);

// Which music the table hears: decided by the server from where the party is and what is going on, so that it is right at
// once. The host only colours it with a mood when the feeling of a scene turns without a fight (world_record.mood).
public static class SceneMusic
{
    public static readonly string[] Moods = ["calm", "tense", "mystery", "sorrow"];
    public static void Feel(Campaign c, string? mood)
    {
        if (mood is null) return;
        c.Mood = Moods.Contains(mood) ? new(mood, c.SceneId) : null;
    }
    public static string? Mood(Campaign c) => CombatEngine.InCombat(c) || c.Mood is not { } mood || mood.SceneId != c.SceneId ? null : mood.Value;

    public static string? Track(Campaign c)
    {
        if (!ContentRuntime.Ready(c)) return null;
        // A person of the story among the foes makes it more than another fight.
        if (CombatEngine.InCombat(c)) return c.Combat!.Units.Any(u => u.Team == "enemy" && u.HitPoints > 0 && Led(c, u)) ? "boss" : "battle";
        return Setting(c);
    }
    private static bool Led(Campaign c, CombatUnit unit)
    {
        try { return BoardCombat.EnemyProfile(c, unit).NpcId is not null; } catch (GameException) { return false; }
    }

    // The kind of place as the adventure has it, or as the host said when it opened the way to a place found in play.
    public static readonly string[] Settings = ["dungeon", "town", "wild"];
    private static string Setting(Campaign c) =>
        c.Adventure!.Scenes.FirstOrDefault(s => s.Id == c.SceneId)?.Setting ?? c.WorldAtlas?.Places.FirstOrDefault(p => p.Id == c.SceneId)?.Setting ?? "wild";
}
