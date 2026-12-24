namespace DiceRealm.Server.Domain;

// The world's time of day: the script's starting time plus the time the party has spent. Weather is the
// current scene's, as the script names it. Both are facts the table shows and the narrator is told.
public static class WorldClock
{
    public static readonly IReadOnlyDictionary<string, string> Weathers = new Dictionary<string, string>
    {
        ["clear"] = "晴", ["rain"] = "雨", ["fog"] = "雾"
    };

    public static int? Minute(Campaign c) =>
        c.Adventure?.Clock is int start ? (int)((start + c.ElapsedSeconds / 60) % 1440) : null;

    // The day of the adventure, from 1.
    public static int? Day(Campaign c) => c.Adventure?.Clock is int start ? (int)((start + c.ElapsedSeconds / 60) / 1440) + 1 : null;

    public static string Part(int minute) => (minute / 60) switch
    {
        < 4 => "深夜", < 6 => "拂晓", < 9 => "早晨", < 11 => "上午", < 13 => "正午",
        < 17 => "下午", < 19 => "黄昏", < 21 => "入夜", _ => "夜里"
    };

    // "第 1 天 18:40（黄昏）" for the narrator; null when the script keeps no clock.
    public static string? Text(Campaign c)
    {
        if (c.Adventure?.Clock is not int start) return null;
        long minutes = start + c.ElapsedSeconds / 60;
        int minute = (int)(minutes % 1440);
        return $"第 {Day(c)} 天 {minute / 60:00}:{minute % 60:00}（{Part(minute)}）";
    }

    public static string? Weather(Campaign c) =>
        ContentRuntime.Ready(c) ? ContentRuntime.Scene(c)?.Weather : null;
    public static string? Ambience(Campaign c) =>
        ContentRuntime.Ready(c) ? ContentRuntime.Scene(c)?.Ambience : null;
}
