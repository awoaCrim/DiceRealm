using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// What the table hears, and what the world remembers of the party.
internal static class SceneMusicTests
{
    public static Task PlaceAndMood()
    {
        Check.Equal("town", SceneMusic.Kind("石丘旅馆", "热闹的大厅")); Check.Equal("dungeon", SceneMusic.Kind("洞穴入口", "林间小路旁的岩洞"));
        Check.Equal("wild", SceneMusic.Kind("三猪小径", "林中的路")); Check.Equal("wild", SceneMusic.Kind("甲", "乙"));
        // The host's word holds for this place, and an unknown one clears it.
        var c = StandardCombatTests.Campaign(); SceneMusic.Feel(c, "tense"); Check.Equal("tense", SceneMusic.Mood(c)!);
        SceneMusic.Feel(c, null); Check.Equal("tense", SceneMusic.Mood(c)!);
        string here = c.SceneId; c.SceneId = "elsewhere"; Check.True(SceneMusic.Mood(c) is null); c.SceneId = here;
        SceneMusic.Feel(c, "none"); Check.True(SceneMusic.Mood(c) is null);
        return Task.CompletedTask;
    }
}
