namespace DiceRealm.Server.Domain;

// A foe that ran from a fight and got away: neither dead nor taken, with the Hit Points it left with. To: where it made for, a
// scene of the adventure; "" where nobody can say.
public sealed record EscapedFoe(string EncounterId, string EnemyId, string Name, string Kind, string From, string To,
    int HitPoints, int MaxHitPoints, long At);

public static class EscapedFoes
{
    // A fight written to be had again and again (Repeatable) has everybody back.
    public static bool Away(Campaign c, string encounterId, string enemyId) => ContentRuntime.Written(c, encounterId)?.Repeatable != true &&
        c.Escaped?.Any(e => e.EncounterId == encounterId && e.EnemyId == enemyId) == true;
    public static void Record(Campaign c, EscapedFoe foe)
    {
        c.Escaped = [.. (c.Escaped ?? []).Where(e => e.EncounterId != foe.EncounterId || e.EnemyId != foe.EnemyId), foe];
    }
    // The host has them back where they ran from (StoryAdvance: this fight is on again).
    public static void Return(Campaign c, IEnumerable<string> encounters)
    {
        var again = encounters.ToHashSet(StringComparer.Ordinal);
        if (c.Escaped is { } away) c.Escaped = away.Where(e => !again.Contains(e.EncounterId)).ToList() is { Count: > 0 } left ? left : null;
    }
    // Whom the party may come upon here: those who ran from this place, to it, or to the one next door.
    public static EscapedFoe[] Near(Campaign c)
    {
        if (c.Escaped is not { Count: > 0 } away) return [];
        var close = WorldRoutes.Exits(c, c.SceneId).Select(e => e.Target).Append(c.SceneId).ToHashSet(StringComparer.Ordinal);
        return [.. away.Where(e => e.From == c.SceneId || close.Contains(e.To)).TakeLast(8)];
    }
}
