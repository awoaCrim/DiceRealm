using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// What the table hears, and what the world remembers of the party.
internal static class SceneMusicTests
{
    public static Task PlaceAndMood()
    {
        // The adventure says what kind of place it is; a place found in play has the host's word for it, and silence is the open country.
        var there = StandardCombatTests.Campaign(); void Set(string? setting) => there.Adventure = there.Adventure! with { Scenes = there.Adventure.Scenes.Select(s => s.Id == there.SceneId ? s with { Setting = setting } : s).ToArray() };
        Set("town"); Check.Equal("town", SceneMusic.Track(there)!); Set("dungeon"); Check.Equal("dungeon", SceneMusic.Track(there)!); Set(null); Check.Equal("wild", SceneMusic.Track(there)!);
        Set("attic"); Check.Throws<ArgumentException>(() => { try { ContentValidator.Validate(there.Adventure!); } catch (Exception e) when (e is not ArgumentException) { throw new ArgumentException(e.Message); } });
        // The host's word holds for this place, and an unknown one clears it.
        var c = StandardCombatTests.Campaign(); SceneMusic.Feel(c, "tense"); Check.Equal("tense", SceneMusic.Mood(c)!);
        SceneMusic.Feel(c, null); Check.Equal("tense", SceneMusic.Mood(c)!);
        string here = c.SceneId; c.SceneId = "elsewhere"; Check.True(SceneMusic.Mood(c) is null); c.SceneId = here;
        SceneMusic.Feel(c, "none"); Check.True(SceneMusic.Mood(c) is null);
        return Task.CompletedTask;
    }
}
