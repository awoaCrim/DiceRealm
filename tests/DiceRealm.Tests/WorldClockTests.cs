using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

internal static class WorldClockTests
{
    public static Task ClockWeatherAndValidation()
    {
        var c = TestContent.Campaign();
        Check.Equal(null, WorldClock.Minute(c));
        Check.Equal(null, WorldClock.Text(c));
        var scene = c.Adventure!.Scenes.First(s => s.Id == c.SceneId);
        c.Adventure = c.Adventure with { Clock = 1050, Scenes = c.Adventure.Scenes.Select(s => s.Id == scene.Id ? s with { Weather = "rain", Ambience = "inn" } : s).ToArray() };
        ContentValidator.Validate(c.Adventure);
        c.ElapsedSeconds = 7 * 3600;
        Check.Equal(1050 + 420 - 1440, WorldClock.Minute(c));
        Check.Equal("第 2 天 00:30（深夜）", WorldClock.Text(c));
        Check.Equal("rain", WorldClock.Weather(c));
        Check.Equal("inn", WorldClock.Ambience(c));
        Check.Throws<GameException>(() => ContentValidator.Validate(c.Adventure with { Clock = 1440 }));
        Check.Throws<GameException>(() => ContentValidator.Validate(c.Adventure with { Scenes = c.Adventure.Scenes.Select(s => s.Id == scene.Id ? s with { Weather = "snow" } : s).ToArray() }));
        return Task.CompletedTask;
    }
}
