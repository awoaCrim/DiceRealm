namespace DiceRealm.Server.Domain;

public sealed record CampaignLifecycle(string Status, string Message, bool CanAct);

// Character conditions survive encounters. A closed battle is historical, not a second
// source of current life/death; zero HP (including stable) alone never means death.
public static class GameLifecycle
{
    public static Character Kill(Character ch, long now) => ch with { Conditions = [.. ch.Conditions.Where(x => x != "Dead"), "Dead"], Dying = null, DiedAtSeconds = now };
    public static bool Dead(Character character) => character.Conditions.Contains("Dead", StringComparer.Ordinal);
    public static bool Dead(Campaign c, string actor) => Dead(PartyEngine.CharacterFor(c, actor)) ||
        CombatEngine.InCombat(c) && c.Combat!.Units.Any(u => u.Id == actor && u.Standard?.Dead == true);
    public static bool GameOver(Campaign c)
    {
        if (c.GameEnded) return true;
        var party = PartyEngine.Characters(c).ToArray();
        return party.Length > 0 && party.All(p => Dead(c, p.Id));
    }
    public static bool CanAct(Campaign c) => !GameOver(c) && PartyEngine.HasCharacter(c) && !Dead(c, c.ActingActorId);
    public static void RequireAction(Campaign c)
    {
        if (GameOver(c)) throw new GameException("game_over", "全体玩家已经死亡，游戏结束。请由 DM 读档或重开。", 409);
        PartyEngine.RequireCharacter(c);
        if (Dead(c, c.ActingActorId)) throw new GameException("character_dead", "角色已经死亡，不能继续行动。仍可阅读、取消等待或由 DM 读档、重开。", 409);
    }
    // Unconscious, a character does nothing of its own; its rolls (a death save) come through their own requests. In a fight the
    // same goes for one stunned, paralysed or otherwise incapacitated; outside it the story says how they come free.
    public static void RequireFree(Campaign c)
    {
        var conditions = c.ActingCharacter.Conditions;
        if (conditions.Contains("Unconscious")) throw new GameException("character_unconscious", "角色昏迷不醒，暂时不能行动。", 409);
        if (CombatEngine.InCombat(c) && conditions.Any(x => x is "Incapacitated" or "Paralyzed" or "Stunned" or "Petrified"))
            throw new GameException("character_incapacitated", "角色动弹不得，暂时不能行动。", 409);
    }
    public static CampaignLifecycle View(Campaign c)
    {
        if (GameOver(c)) return new("game_over", "全体玩家已经死亡，游戏结束。请由 DM 读档或重开。", false);
        bool alive = PartyEngine.HasCharacter(c) && !Dead(c, c.ActingActorId);
        string way = PartyEngine.HasCharacter(c) && !alive ? Revivals.Way(c, c.ActingCharacter) : "";
        return new("active", !PartyEngine.HasCharacter(c) || alive ? "" : way == "" ? "你的角色已经死亡，还可以看队友的冒险。" : "你的角色已经死亡，队友还能复活你：" + way + "。", alive);
    }
    internal static void SynchronizeDeaths(Campaign c)
    {
        if (CombatEngine.InCombat(c))
        foreach (var (actor, character) in PartyEngine.Characters(c, includeRevoked: true).ToArray())
            if (!Dead(character) && c.Combat!.Units.Any(u => u.Id == actor && u.Standard?.Dead == true))
                PartyEngine.SetCharacter(c, actor, Kill(character, c.ElapsedSeconds));
        c.GameEnded = GameOver(c);
    }
}
