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
        return Kind(c, c.SceneId);
    }
    private static bool Led(Campaign c, CombatUnit unit)
    {
        try { return BoardCombat.EnemyProfile(c, unit).NpcId is not null; } catch (GameException) { return false; }
    }

    // The kind of place, read from what the adventure says of it; its name counts for more than its description, and a place
    // that says nothing sounds like the open country.
    private static readonly (string Kind, string[] Words)[] Places =
    [
        ("dungeon", ["洞", "窟", "穴", "地窖", "地牢", "墓", "矿", "堡", "隧道", "窝点", "巢", "密室", "牢", "遗迹", "废墟", "祭坛", "圣坛", "深渊", "地下", "塔", "通道", "营房", "岗哨", "cave", "crypt", "tomb", "dungeon", "mine", "ruin", "keep", "tunnel", "lair"]),
        ("town", ["镇", "村", "城", "旅馆", "酒馆", "客栈", "店", "商", "铺", "农场", "果园", "市场", "大厅", "神殿", "教堂", "兑换所", "补给", "港", "广场", "街", "town", "village", "inn", "tavern", "market", "shop", "farm"]),
        ("wild", ["林", "径", "小路", "大道", "山", "岩", "河", "溪", "湖", "海", "原野", "荒", "沼", "丘", "谷", "井", "营地", "forest", "trail", "road", "hill", "river", "wild", "swamp"])
    ];
    public static string Kind(Campaign c, string sceneId)
    {
        var scene = Adventure.ForScene(c, sceneId);
        if (c.Adventure!.Scenes.FirstOrDefault(s => s.Id == sceneId)?.Ambience == "inn") return "town";
        return Kind(scene.Title, scene.Summary + scene.Prompt);
    }
    public static string Kind(string title, string text)
    {
        int Score(string[] words) => words.Sum(w => (title.Contains(w, StringComparison.OrdinalIgnoreCase) ? 6 : 0) + (text.Contains(w, StringComparison.OrdinalIgnoreCase) ? 1 : 0));
        var best = Places.Select(p => (p.Kind, Score: Score(p.Words))).MaxBy(p => p.Score);
        return best.Score == 0 ? "wild" : best.Kind;
    }
}
